using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace GuessNumber.Core.Network;

public static class ProtocolConstants
{
    public const int DefaultTcpPort = 5555;
    public const int DefaultDiscoveryPort = 5556;
    public const string DiscoveryMagic = "GUESS_NUMBER_CSHARP_V1";
}

public static class MsgType
{
    // Client -> Serveur
    public const string Hello = "hello";
    public const string Guess = "guess";
    public const string Chat = "chat";
    public const string StartGame = "start_game";
    public const string NextRound = "next_round";
    public const string AddBot = "add_bot";
    public const string RemovePlayer = "remove_player";
    public const string UpdateConfig = "update_config";
    public const string Leave = "leave";

    // Serveur -> Client
    public const string Welcome = "welcome";
    public const string Error = "error";
    public const string GameState = "game_state";
    public const string GuessResult = "guess_result";
    public const string RoundOver = "round_over";
    public const string MatchOver = "match_over";
    public const string ChatBroadcast = "chat_broadcast";
    public const string SystemNotice = "system_notice";
    public const string HostClosed = "host_closed";
}

public sealed class WireMessage
{
    public string Type { get; set; } = string.Empty;
    public JsonElement Payload { get; set; }
}

public sealed class DiscoveredServerInfo
{
    public string Magic { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public int TcpPort { get; set; }
    public string Status { get; set; } = string.Empty;
    public int Players { get; set; }
    public int MaxPlayers { get; set; }
    public string Ip { get; set; } = string.Empty;
}

public static class ProtocolHelper
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static byte[] EncodeMessage<T>(string type, T payload)
    {
        var envelope = new { type, payload };
        var json = JsonSerializer.Serialize(envelope, JsonOptions) + "\n";
        return Encoding.UTF8.GetBytes(json);
    }

    public static T? DeserializePayload<T>(JsonElement element)
    {
        if (element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return default;
        return element.Deserialize<T>(JsonOptions);
    }

    public static List<string> GetLocalIPv4Addresses()
    {
        var ips = new List<string>();
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("8.8.8.8", 80);
            if (socket.LocalEndPoint is IPEndPoint ep && !IPAddress.IsLoopback(ep.Address))
                ips.Add(ep.Address.ToString());
        }
        catch
        {
            // Ignoré si hors ligne
        }

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(ua.Address))
                    {
                        var str = ua.Address.ToString();
                        if (!ips.Contains(str))
                            ips.Add(str);
                    }
                }
            }
        }
        catch
        {
            // Ignoré
        }

        if (!ips.Contains("127.0.0.1"))
            ips.Add("127.0.0.1");
        return ips;
    }
}
