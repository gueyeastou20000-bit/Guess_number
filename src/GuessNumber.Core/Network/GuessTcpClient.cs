using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace GuessNumber.Core.Network;

public sealed record NetworkEvent(string Type, JsonElement Payload);

/// <summary>
/// Client TCP asynchrone se connectant à un serveur GuessTcpServer.
/// </summary>
public sealed class GuessTcpClient : IDisposable
{
    private TcpClient? _tcpClient;
    private NetworkStream? _stream;
    private CancellationTokenSource? _cts;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public ConcurrentQueue<NetworkEvent> Events { get; } = new();
    public string? PlayerId { get; private set; }
    public string? PlayerName { get; private set; }
    public bool IsHost { get; private set; }
    public bool IsConnected { get; private set; }

    public async Task ConnectAsync(
        string host,
        int port = ProtocolConstants.DefaultTcpPort,
        string name = "Joueur",
        string? hostToken = null,
        int timeoutMs = 5000)
    {
        Disconnect();

        var client = new TcpClient { NoDelay = true };
        using var timeoutCts = new CancellationTokenSource(timeoutMs);
        await client.ConnectAsync(host, port, timeoutCts.Token);

        _tcpClient = client;
        _stream = client.GetStream();
        _cts = new CancellationTokenSource();
        IsConnected = true;

        _ = Task.Run(() => ReceiveLoopAsync(_cts.Token));

        await SendAsync(MsgType.Hello, new
        {
            name = string.IsNullOrWhiteSpace(name) ? "Joueur" : name.Trim(),
            hostToken
        });
    }

    public void Disconnect()
    {
        var wasConnected = IsConnected;
        IsConnected = false;

        if (wasConnected && _stream is not null)
        {
            try
            {
                var bytes = ProtocolHelper.EncodeMessage(MsgType.Leave, new { });
                _stream.Write(bytes, 0, bytes.Length);
            }
            catch
            {
                // Ignoré
            }
        }

        try { _cts?.Cancel(); } catch { }
        try { _stream?.Close(); } catch { }
        try { _tcpClient?.Close(); } catch { }

        _stream = null;
        _tcpClient = null;
        PlayerId = null;
        IsHost = false;
    }

    public void Dispose() => Disconnect();

    public async Task SendAsync<T>(string msgType, T payload)
    {
        if (!IsConnected || _stream is null)
            throw new InvalidOperationException("Non connecté au serveur TCP.");

        var bytes = ProtocolHelper.EncodeMessage(msgType, payload);
        await _sendLock.WaitAsync();
        try
        {
            await _stream.WriteAsync(bytes);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public Task SendGuessAsync(int guess) => SendAsync(MsgType.Guess, new { guess });
    public Task SendChatAsync(string text) => SendAsync(MsgType.Chat, new { text });
    public Task SendStartGameAsync() => SendAsync(MsgType.StartGame, new { });
    public Task SendNextRoundAsync() => SendAsync(MsgType.NextRound, new { });
    public Task SendAddBotAsync(string strategy = "Binary") => SendAsync(MsgType.AddBot, new { strategy });
    public Task SendRemovePlayerAsync(string playerId) => SendAsync(MsgType.RemovePlayer, new { playerId });

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        if (_stream is null) return;
        try
        {
            using var reader = new StreamReader(_stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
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
                if (msg.Type == MsgType.Welcome)
                {
                    if (msg.Payload.TryGetProperty("playerId", out var pid))
                        PlayerId = pid.GetString();
                    if (msg.Payload.TryGetProperty("playerName", out var pname))
                        PlayerName = pname.GetString();
                    if (msg.Payload.TryGetProperty("isHost", out var phost))
                        IsHost = phost.GetBoolean();
                }

                Events.Enqueue(new NetworkEvent(msg.Type, msg.Payload.Clone()));
            }
        }
        catch
        {
            // Fin de connexion
        }

        if (IsConnected)
        {
            IsConnected = false;
            var payload = JsonSerializer.SerializeToElement(
                new { reason = "Connexion perdue avec le serveur TCP." },
                ProtocolHelper.JsonOptions);
            Events.Enqueue(new NetworkEvent("disconnected", payload));
        }
    }

    public static async Task<List<DiscoveredServerInfo>> DiscoverLanServersAsync(int timeoutMs = 1100)
    {
        var results = new Dictionary<(string Ip, int Port), DiscoveredServerInfo>();
        using var udp = new UdpClient { EnableBroadcast = true };
        var probe = Encoding.UTF8.GetBytes(ProtocolConstants.DiscoveryMagic);

        foreach (var target in new[] { IPAddress.Broadcast, IPAddress.Loopback })
        {
            try
            {
                await udp.SendAsync(probe, probe.Length, new IPEndPoint(target, ProtocolConstants.DefaultDiscoveryPort));
            }
            catch
            {
                // Ignoré
            }
        }

        var deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero) break;

            using var cts = new CancellationTokenSource(remaining);
            try
            {
                var res = await udp.ReceiveAsync(cts.Token);
                var json = Encoding.UTF8.GetString(res.Buffer);
                var info = JsonSerializer.Deserialize<DiscoveredServerInfo>(json, ProtocolHelper.JsonOptions);
                if (info is not null && info.Magic == ProtocolConstants.DiscoveryMagic)
                {
                    var ip = res.RemoteEndPoint.Address.ToString();
                    info.Ip = ip;
                    results[(ip, info.TcpPort)] = info;
                }
            }
            catch
            {
                break;
            }
        }

        return results.Values.ToList();
    }
}
