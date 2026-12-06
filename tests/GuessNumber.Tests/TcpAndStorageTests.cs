using GuessNumber.Core.Models;
using GuessNumber.Core.Network;
using GuessNumber.Core.Storage;

namespace GuessNumber.Tests;

public class TcpAndStorageTests
{
    private static async Task<NetworkEvent> WaitForEventAsync(GuessTcpClient client, string type, int timeoutMs = 4000)
    {
        var deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTimeOffset.UtcNow < deadline)
        {
            while (client.Events.TryDequeue(out var ev))
            {
                if (ev.Type == type)
                    return ev;
            }
            await Task.Delay(25);
        }
        throw new TimeoutException($"Événement {type} non reçu dans les délais.");
    }

    [Fact]
    public async Task MultiClientTcpMatch_SavesJsonHistoryAndLeaderboard()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "GuessNumberTest_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);

        try
        {
            var storage = new JsonGameStorage(tempDir);
            var cfg = new GameConfig
            {
                InitialMin = 1,
                InitialMax = 20,
                MoveMode = MoveMode.RandomInBounds,
                MaxRounds = 1,
                TurnTimeoutSeconds = 0
            };

            using var server = new GuessTcpServer("127.0.0.1", 0, cfg, storage, "HostMachine", botDelayMs: 25);
            var port = server.Start();

            using var hostClient = new GuessTcpClient();
            using var peerClient = new GuessTcpClient();

            await hostClient.ConnectAsync("127.0.0.1", port, "HostMachine", server.HostToken);
            await WaitForEventAsync(hostClient, MsgType.Welcome);

            await peerClient.ConnectAsync("127.0.0.1", port, "ClientMachine");
            await WaitForEventAsync(peerClient, MsgType.Welcome);

            await hostClient.SendStartGameAsync();

            PublicGameState? latest = null;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(8);
            while (DateTimeOffset.UtcNow < deadline)
            {
                foreach (var cl in new[] { hostClient, peerClient })
                {
                    while (cl.Events.TryDequeue(out var ev))
                    {
                        if (ev.Type == MsgType.GameState)
                            latest = ProtocolHelper.DeserializePayload<PublicGameState>(ev.Payload);
                    }
                }

                if (latest?.Status == "match_over")
                    break;

                if (latest?.Status == "playing")
                {
                    var guess = (latest.CurrentMin + latest.CurrentMax) / 2;
                    if (latest.CurrentTurnPlayerId == hostClient.PlayerId)
                    {
                        await hostClient.SendGuessAsync(guess);
                        latest = null;
                    }
                    else if (latest.CurrentTurnPlayerId == peerClient.PlayerId)
                    {
                        await peerClient.SendGuessAsync(guess);
                        latest = null;
                    }
                }

                await Task.Delay(25);
            }

            Assert.NotNull(latest);
            Assert.Equal("match_over", latest!.Status);

            var history = storage.LoadHistory();
            Assert.Single(history);

            var session = storage.LoadSession(history[0].File);
            Assert.NotNull(session);
            Assert.NotEmpty(session!.Moves);
            Assert.Equal(2, session.Players.Count);

            var leaderboard = storage.LoadLeaderboard();
            Assert.Equal(2, leaderboard.Count);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task HostWithBots_PlaysAutomaticallyAndSavesJson()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "GuessNumberBots_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);

        try
        {
            var storage = new JsonGameStorage(tempDir);
            var cfg = new GameConfig
            {
                InitialMin = 1,
                InitialMax = 15,
                MoveMode = MoveMode.RandomInBounds,
                MaxRounds = 1,
                TurnTimeoutSeconds = 0
            };

            using var server = new GuessTcpServer("127.0.0.1", 0, cfg, storage, "HostBotArena", botDelayMs: 20);
            var port = server.Start();

            using var hostClient = new GuessTcpClient();
            await hostClient.ConnectAsync("127.0.0.1", port, "HostPlayer", server.HostToken);
            await WaitForEventAsync(hostClient, MsgType.Welcome);

            await hostClient.SendAddBotAsync("Binary");
            await hostClient.SendAddBotAsync("Random");
            await Task.Delay(120);
            await hostClient.SendStartGameAsync();

            var matchOver = false;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(8);
            while (DateTimeOffset.UtcNow < deadline && !matchOver)
            {
                while (hostClient.Events.TryDequeue(out var ev))
                {
                    if (ev.Type == MsgType.GameState)
                    {
                        var st = ProtocolHelper.DeserializePayload<PublicGameState>(ev.Payload);
                        if (st?.Status == "playing" && st.CurrentTurnPlayerId == hostClient.PlayerId)
                        {
                            var mid = (st.CurrentMin + st.CurrentMax) / 2;
                            await hostClient.SendGuessAsync(mid);
                        }
                    }
                    else if (ev.Type == MsgType.MatchOver)
                    {
                        matchOver = true;
                        break;
                    }
                }
                await Task.Delay(20);
            }

            Assert.True(matchOver);
            var history = storage.LoadHistory();
            Assert.Single(history);
            Assert.Equal(3, history[0].PlayerCount);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
