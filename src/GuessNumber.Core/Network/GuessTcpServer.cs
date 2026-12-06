using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GuessNumber.Core.Engine;
using GuessNumber.Core.Models;
using GuessNumber.Core.Storage;

namespace GuessNumber.Core.Network;

/// <summary>
/// Serveur TCP multijoueur hébergeant la partie, gérant les clients, les bots IA et la sauvegarde JSON.
/// </summary>
public sealed class GuessTcpServer : IDisposable
{
    private sealed class ClientConnection
    {
        public required TcpClient TcpClient { get; init; }
        public required NetworkStream Stream { get; init; }
        public required string PlayerId { get; init; }
        public required string PlayerName { get; init; }
        public required bool IsHost { get; init; }
        public SemaphoreSlim SendLock { get; } = new(1, 1);
    }

    private readonly object _sync = new();
    private readonly Dictionary<string, ClientConnection> _clients = [];
    private readonly HashSet<string> _savedSessionIds = [];
    private readonly string _bindHost;
    private readonly int _requestedPort;
    private readonly int _botDelayMs;

    private TcpListener? _listener;
    private UdpClient? _discoveryUdp;
    private CancellationTokenSource? _cts;

    private DateTimeOffset _turnStartedAt = DateTimeOffset.UtcNow;
    private (string SessionId, int Round, int Turn)? _botScheduledTurn;
    private DateTimeOffset _botDueAt = DateTimeOffset.UtcNow;

    public GuessGameEngine Engine { get; }
    public JsonGameStorage Storage { get; }
    public string HostName { get; }
    public string HostToken { get; }
    public int Port { get; private set; }
    public bool IsRunning { get; private set; }
    public string? LastSavedPath { get; private set; }

    public event Action<string>? OnLog;
    public event Action<string>? OnSessionSaved;

    public GuessTcpServer(
        string bindHost = "0.0.0.0",
        int port = ProtocolConstants.DefaultTcpPort,
        GameConfig? config = null,
        JsonGameStorage? storage = null,
        string hostName = "Hôte",
        int botDelayMs = 750)
    {
        _bindHost = bindHost;
        _requestedPort = port;
        _botDelayMs = Math.Max(10, botDelayMs);
        HostName = string.IsNullOrWhiteSpace(hostName) ? "Hôte" : hostName.Trim();
        Storage = storage ?? new JsonGameStorage();
        Engine = new GuessGameEngine(config);
        HostToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    }

    public int Start()
    {
        if (IsRunning) return Port;

        var bindIp = _bindHost == "0.0.0.0" ? IPAddress.Any : IPAddress.Parse(_bindHost);
        _listener = new TcpListener(bindIp, _requestedPort);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

        _cts = new CancellationTokenSource();
        IsRunning = true;

        _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
        _ = Task.Run(() => TickLoopAsync(_cts.Token));
        StartDiscoveryResponder(_cts.Token);

        OnLog?.Invoke($"Serveur TCP démarré sur {_bindHost}:{Port}");
        return Port;
    }

    public void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;

        List<ClientConnection> clientsSnapshot;
        lock (_sync)
        {
            if (Engine.Moves.Count > 0 && !_savedSessionIds.Contains(Engine.SessionId))
                PersistCurrentSessionLocked();

            clientsSnapshot = _clients.Values.ToList();
            _clients.Clear();
        }

        var closePayload = ProtocolHelper.EncodeMessage(
            MsgType.HostClosed,
            new { reason = "L'hébergeur a fermé le serveur." });

        foreach (var conn in clientsSnapshot)
        {
            try { conn.Stream.Write(closePayload, 0, closePayload.Length); } catch { }
            try { conn.TcpClient.Close(); } catch { }
        }

        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _discoveryUdp?.Close(); } catch { }

        _listener = null;
        _discoveryUdp = null;
        OnLog?.Invoke("Serveur TCP arrêté.");
    }

    public void Dispose() => Stop();

    private void StartDiscoveryResponder(CancellationToken ct)
    {
        try
        {
            _discoveryUdp = new UdpClient(ProtocolConstants.DefaultDiscoveryPort)
            {
                EnableBroadcast = true
            };
            _ = Task.Run(() => DiscoveryLoopAsync(ct), ct);
        }
        catch
        {
            _discoveryUdp = null;
        }
    }

    private async Task DiscoveryLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _discoveryUdp is not null)
        {
            try
            {
                var result = await _discoveryUdp.ReceiveAsync(ct);
                var msg = Encoding.UTF8.GetString(result.Buffer).Trim();
                if (msg != ProtocolConstants.DiscoveryMagic) continue;

                DiscoveredServerInfo info;
                lock (_sync)
                {
                    info = new DiscoveredServerInfo
                    {
                        Magic = ProtocolConstants.DiscoveryMagic,
                        HostName = HostName,
                        TcpPort = Port,
                        Status = Engine.Status,
                        Players = Engine.ActivePlayers().Count,
                        MaxPlayers = Engine.Config.MaxPlayers
                    };
                }

                var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(info, ProtocolHelper.JsonOptions));
                await _discoveryUdp.SendAsync(bytes, bytes.Length, result.RemoteEndPoint);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                if (!IsRunning) break;
            }
        }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null)
        {
            try
            {
                var tcpClient = await _listener.AcceptTcpClientAsync(ct);
                tcpClient.NoDelay = true;
                _ = Task.Run(() => HandleClientAsync(tcpClient, ct), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                if (!IsRunning) break;
            }
        }
    }

    private async Task HandleClientAsync(TcpClient tcpClient, CancellationToken ct)
    {
        ClientConnection? conn = null;
        try
        {
            using var stream = tcpClient.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);

            // Attente du handshake HELLO (max 5 secondes)
            using var helloCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            helloCts.CancelAfter(TimeSpan.FromSeconds(5));

            var helloLine = await reader.ReadLineAsync(helloCts.Token);
            if (string.IsNullOrWhiteSpace(helloLine)) return;

            var helloMsg = JsonSerializer.Deserialize<WireMessage>(helloLine, ProtocolHelper.JsonOptions);
            if (helloMsg?.Type != MsgType.Hello)
            {
                await SendRawAsync(stream, MsgType.Error, new { message = "Handshake HELLO attendu." });
                return;
            }

            conn = await RegisterClientAsync(tcpClient, stream, helloMsg.Payload);
            if (conn is null) return;

            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;

                WireMessage? msg;
                try
                {
                    msg = JsonSerializer.Deserialize<WireMessage>(line, ProtocolHelper.JsonOptions);
                }
                catch
                {
                    continue;
                }

                if (msg is null) continue;
                if (msg.Type == MsgType.Leave) break;
                await DispatchClientMessageAsync(conn, msg);
            }
        }
        catch
        {
            // Déconnexion réseau
        }
        finally
        {
            if (conn is not null)
                await DisconnectClientAsync(conn);
            else
                try { tcpClient.Close(); } catch { }
        }
    }

    private async Task<ClientConnection?> RegisterClientAsync(
        TcpClient tcpClient,
        NetworkStream stream,
        JsonElement payload)
    {
        var name = payload.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "Joueur" : "Joueur";
        var token = payload.TryGetProperty("hostToken", out var tokEl) ? tokEl.GetString() : null;
        var isHost = token == HostToken;

        ClientConnection conn;
        byte[] welcomeBytes;
        lock (_sync)
        {
            if (Engine.Status != "lobby")
            {
                var errBytes = ProtocolHelper.EncodeMessage(MsgType.Error, new
                {
                    message = "Une partie est déjà en cours. Attendez le retour au lobby."
                });
                _ = stream.WriteAsync(errBytes);
                return null;
            }

            PlayerState player;
            try
            {
                player = Engine.AddPlayer(name, isHost: isHost, isBot: false);
            }
            catch (Exception ex)
            {
                var errBytes = ProtocolHelper.EncodeMessage(MsgType.Error, new { message = ex.Message });
                _ = stream.WriteAsync(errBytes);
                return null;
            }

            conn = new ClientConnection
            {
                TcpClient = tcpClient,
                Stream = stream,
                PlayerId = player.PlayerId,
                PlayerName = player.Name,
                IsHost = isHost
            };
            _clients[player.PlayerId] = conn;

            welcomeBytes = ProtocolHelper.EncodeMessage(MsgType.Welcome, new
            {
                playerId = player.PlayerId,
                playerName = player.Name,
                isHost,
                state = Engine.ToPublicState()
            });
        }

        await SendBytesAsync(conn, welcomeBytes);
        OnLog?.Invoke($"Connexion TCP de {conn.PlayerName} ({tcpClient.Client.RemoteEndPoint})");
        await BroadcastNoticeAsync($"{conn.PlayerName} a rejoint la partie.");
        await BroadcastStateAsync();
        return conn;
    }

    private async Task DisconnectClientAsync(ClientConnection conn)
    {
        PlayerState? removed;
        lock (_sync)
        {
            _clients.Remove(conn.PlayerId);
            removed = Engine.RemovePlayer(conn.PlayerId);
            if (Engine.Status == "match_over" && Engine.Moves.Count > 0)
                PersistCurrentSessionLocked();
            ResetTurnTimersLocked();
        }

        try { conn.TcpClient.Close(); } catch { }

        if (removed is not null)
        {
            OnLog?.Invoke($"Déconnexion de {removed.Name}");
            await BroadcastNoticeAsync($"{removed.Name} s'est déconnecté(e).");
            await BroadcastStateAsync();
        }
    }

    private async Task DispatchClientMessageAsync(ClientConnection conn, WireMessage msg)
    {
        switch (msg.Type)
        {
            case MsgType.Chat:
            {
                var text = msg.Payload.TryGetProperty("text", out var tEl) ? tEl.GetString()?.Trim() : null;
                if (!string.IsNullOrEmpty(text))
                {
                    if (text.Length > 300) text = text[..300];
                    await BroadcastAllAsync(MsgType.ChatBroadcast, new
                    {
                        senderId = conn.PlayerId,
                        senderName = conn.PlayerName,
                        text
                    });
                }
                return;
            }
            case MsgType.Guess:
                await HandleGuessAsync(conn, msg.Payload);
                return;
        }

        if (!conn.IsHost)
        {
            await SendToClientAsync(conn, MsgType.Error, new { message = "Action réservée à l'hébergeur." });
            return;
        }

        switch (msg.Type)
        {
            case MsgType.StartGame:
            {
                var (ok, err) = await StartGameAsync();
                if (!ok) await SendToClientAsync(conn, MsgType.Error, new { message = err });
                break;
            }
            case MsgType.NextRound:
            {
                var (ok, err) = await NextRoundAsync();
                if (!ok) await SendToClientAsync(conn, MsgType.Error, new { message = err });
                break;
            }
            case MsgType.AddBot:
            {
                var stratStr = msg.Payload.TryGetProperty("strategy", out var sEl) ? sEl.GetString() : null;
                var strategy = string.Equals(stratStr, "Random", StringComparison.OrdinalIgnoreCase)
                    ? BotStrategy.Random
                    : BotStrategy.Binary;
                var (ok, err) = await AddBotAsync(strategy);
                if (!ok) await SendToClientAsync(conn, MsgType.Error, new { message = err });
                break;
            }
            case MsgType.RemovePlayer:
            {
                var targetId = msg.Payload.TryGetProperty("playerId", out var pEl) ? pEl.GetString() ?? "" : "";
                var (ok, err) = await KickPlayerAsync(targetId);
                if (!ok) await SendToClientAsync(conn, MsgType.Error, new { message = err });
                break;
            }
        }
    }

    public async Task<(bool Ok, string Error)> AddBotAsync(BotStrategy strategy = BotStrategy.Binary)
    {
        PlayerState bot;
        lock (_sync)
        {
            if (Engine.Status != "lobby")
                return (false, "Ajoutez les bots avant de lancer la partie.");

            var botCount = Engine.Players.Count(p => p.IsBot) + 1;
            var name = strategy == BotStrategy.Binary ? $"Bot-Dicho-{botCount}" : $"Bot-Alea-{botCount}";
            try
            {
                bot = Engine.AddPlayer(name, isHost: false, isBot: true, botStrategy: strategy);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        await BroadcastNoticeAsync($"Bot IA ajouté : {bot.Name} ({bot.BotStrategy}).");
        await BroadcastStateAsync();
        return (true, "");
    }

    public async Task<(bool Ok, string Error)> KickPlayerAsync(string playerId)
    {
        PlayerState? target;
        ClientConnection? conn = null;
        lock (_sync)
        {
            target = Engine.GetPlayer(playerId);
            if (target is null) return (false, "Joueur introuvable.");
            if (target.IsHost) return (false, "Impossible d'expulser l'hébergeur.");

            _clients.TryGetValue(playerId, out conn);
            _clients.Remove(playerId);
            Engine.RemovePlayer(playerId);
        }

        if (conn is not null)
        {
            await SendToClientAsync(conn, MsgType.Error, new { message = "Vous avez été retiré de la salle par l'hôte." });
            try { conn.TcpClient.Close(); } catch { }
        }

        await BroadcastNoticeAsync($"{target.Name} a été retiré(e) de la salle.");
        await BroadcastStateAsync();
        return (true, "");
    }

    public async Task<(bool Ok, string Error)> StartGameAsync()
    {
        string notice;
        lock (_sync)
        {
            if (Engine.Status is not ("lobby" or "match_over"))
                return (false, "Une partie est déjà en cours.");

            try
            {
                Engine.StartMatch();
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
            ResetTurnTimersLocked();
            notice = $"La partie commence ! Manche 1/{Engine.Config.MaxRounds} — Bornes [{Engine.CurrentMin}, {Engine.CurrentMax}].";
        }

        await BroadcastNoticeAsync(notice);
        await BroadcastStateAsync();
        return (true, "");
    }

    public async Task<(bool Ok, string Error)> NextRoundAsync()
    {
        string notice;
        lock (_sync)
        {
            if (Engine.Status != "round_over")
                return (false, "La manche actuelle n'est pas terminée.");

            Engine.StartNextRound();
            ResetTurnTimersLocked();
            notice = $"Manche {Engine.CurrentRound}/{Engine.Config.MaxRounds} — Bornes [{Engine.CurrentMin}, {Engine.CurrentMax}].";
        }

        await BroadcastNoticeAsync(notice);
        await BroadcastStateAsync();
        return (true, "");
    }

    private async Task HandleGuessAsync(ClientConnection conn, JsonElement payload)
    {
        if (!payload.TryGetProperty("guess", out var guessEl) || !guessEl.TryGetInt32(out var guessVal))
        {
            await SendToClientAsync(conn, MsgType.Error, new { message = "Veuillez entrer un entier valide." });
            return;
        }

        List<(string Type, byte[] Data)> outgoing;
        lock (_sync)
        {
            MoveRecord record;
            try
            {
                record = Engine.SubmitGuess(conn.PlayerId, guessVal);
            }
            catch (Exception ex)
            {
                _ = SendToClientAsync(conn, MsgType.Error, new { message = ex.Message });
                return;
            }

            outgoing = BuildAfterMoveMessagesLocked(record);
        }

        await BroadcastBatchAsync(outgoing);
    }

    private List<(string Type, byte[] Data)> BuildAfterMoveMessagesLocked(MoveRecord record)
    {
        ResetTurnTimersLocked();
        var list = new List<(string, byte[])>
        {
            (MsgType.GuessResult, ProtocolHelper.EncodeMessage(MsgType.GuessResult, record.ToPublic()))
        };

        if (Engine.Status == "round_over")
        {
            list.Add((MsgType.RoundOver, ProtocolHelper.EncodeMessage(MsgType.RoundOver, new
            {
                roundNumber = record.RoundNumber,
                winnerId = record.PlayerId,
                winnerName = record.PlayerName,
                winningNumber = record.SecretBefore,
                totalTurns = record.TurnNumber
            })));
        }
        else if (Engine.Status == "match_over")
        {
            var savedPath = PersistCurrentSessionLocked();
            var winners = Engine.GetMatchWinners().Select(w => w.Name).ToList();
            list.Add((MsgType.MatchOver, ProtocolHelper.EncodeMessage(MsgType.MatchOver, new
            {
                winners,
                savedJsonPath = savedPath,
                winningNumber = record.Outcome == "trouve" ? (int?)record.SecretBefore : null
            })));
        }

        list.Add((MsgType.GameState, ProtocolHelper.EncodeMessage(MsgType.GameState, BuildPublicStateLocked())));
        return list;
    }

    private PublicGameState BuildPublicStateLocked()
    {
        var state = Engine.ToPublicState();
        if (Engine.Status == "playing" && Engine.Config.TurnTimeoutSeconds > 0)
        {
            var elapsed = (DateTimeOffset.UtcNow - _turnStartedAt).TotalSeconds;
            state.TurnRemainingSeconds = Math.Max(0, Math.Round(Engine.Config.TurnTimeoutSeconds - elapsed, 1));
        }
        state.LastSavedPath = LastSavedPath;
        return state;
    }

    private string? PersistCurrentSessionLocked()
    {
        if (_savedSessionIds.Contains(Engine.SessionId))
            return LastSavedPath;

        var record = Engine.ToSessionRecord(HostName);
        var path = Storage.SaveSession(record);
        _savedSessionIds.Add(Engine.SessionId);
        LastSavedPath = path;
        OnLog?.Invoke($"Partie sauvegardée en JSON : {path}");
        OnSessionSaved?.Invoke(path);
        return path;
    }

    private void ResetTurnTimersLocked()
    {
        _turnStartedAt = DateTimeOffset.UtcNow;
        _botScheduledTurn = null;
    }

    private async Task TickLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(120, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            List<(string Type, byte[] Data)>? outgoing = null;
            var now = DateTimeOffset.UtcNow;

            lock (_sync)
            {
                if (Engine.Status != "playing") continue;
                var turnPlayer = Engine.CurrentTurnPlayer();
                if (turnPlayer is null) continue;

                if (turnPlayer.IsBot)
                {
                    var key = (Engine.SessionId, Engine.CurrentRound, Engine.TurnNumber);
                    if (_botScheduledTurn != key)
                    {
                        _botScheduledTurn = key;
                        _botDueAt = now.AddMilliseconds(_botDelayMs);
                    }
                    else if (now >= _botDueAt)
                    {
                        var guess = Engine.ChooseBotGuess(turnPlayer);
                        var record = Engine.SubmitGuess(turnPlayer.PlayerId, guess);
                        outgoing = BuildAfterMoveMessagesLocked(record);
                    }
                }
                else if (Engine.Config.TurnTimeoutSeconds > 0 &&
                         (now - _turnStartedAt).TotalSeconds >= Engine.Config.TurnTimeoutSeconds)
                {
                    var record = Engine.HandleTimeout();
                    if (record is not null)
                        outgoing = BuildAfterMoveMessagesLocked(record);
                }
            }

            if (outgoing is not null)
                await BroadcastBatchAsync(outgoing);
        }
    }

    private Task BroadcastNoticeAsync(string text) =>
        BroadcastAllAsync(MsgType.SystemNotice, new { text });

    private Task BroadcastStateAsync()
    {
        PublicGameState state;
        lock (_sync) state = BuildPublicStateLocked();
        return BroadcastAllAsync(MsgType.GameState, state);
    }

    private Task BroadcastAllAsync<T>(string type, T payload)
    {
        var bytes = ProtocolHelper.EncodeMessage(type, payload);
        return BroadcastBytesAsync(bytes);
    }

    private async Task BroadcastBatchAsync(List<(string Type, byte[] Data)> batch)
    {
        foreach (var (_, data) in batch)
            await BroadcastBytesAsync(data);
    }

    private async Task BroadcastBytesAsync(byte[] bytes)
    {
        List<ClientConnection> snapshot;
        lock (_sync) snapshot = _clients.Values.ToList();

        foreach (var conn in snapshot)
            await SendBytesAsync(conn, bytes);
    }

    private static Task SendToClientAsync<T>(ClientConnection conn, string type, T payload) =>
        SendBytesAsync(conn, ProtocolHelper.EncodeMessage(type, payload));

    private static async Task SendBytesAsync(ClientConnection conn, byte[] bytes)
    {
        await conn.SendLock.WaitAsync();
        try
        {
            await conn.Stream.WriteAsync(bytes);
        }
        catch
        {
            // Ignoré si le client vient de se déconnecter
        }
        finally
        {
            conn.SendLock.Release();
        }
    }

    private static async Task SendRawAsync<T>(NetworkStream stream, string type, T payload)
    {
        try
        {
            var bytes = ProtocolHelper.EncodeMessage(type, payload);
            await stream.WriteAsync(bytes);
        }
        catch
        {
            // Ignoré
        }
    }
}
