using System.Text.Json;
using GuessNumber.Core.Models;

namespace GuessNumber.Core.Storage;

/// <summary>
/// Persistance JSON côté hébergeur : sessions détaillées, historique global et classement.
/// </summary>
public sealed class JsonGameStorage
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public string BaseDirectory { get; }
    public string SessionsDirectory { get; }
    public string HistoryFilePath { get; }
    public string LeaderboardFilePath { get; }

    public JsonGameStorage(string? baseDirectory = null)
    {
        BaseDirectory = baseDirectory ?? Path.Combine(AppContext.BaseDirectory, "data");
        SessionsDirectory = Path.Combine(BaseDirectory, "sessions");
        HistoryFilePath = Path.Combine(BaseDirectory, "history.json");
        LeaderboardFilePath = Path.Combine(BaseDirectory, "leaderboard.json");
        EnsureDirectories();
    }

    private void EnsureDirectories()
    {
        Directory.CreateDirectory(BaseDirectory);
        Directory.CreateDirectory(SessionsDirectory);
    }

    public string SaveSession(SessionRecord record)
    {
        EnsureDirectories();
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var sessionPath = Path.Combine(SessionsDirectory, $"session_{stamp}_{record.SessionId}.json");
        WriteJsonAtomic(sessionPath, record);

        var history = LoadHistory();
        history.RemoveAll(h => h.SessionId == record.SessionId);
        history.Insert(0, new HistorySummary
        {
            SessionId = record.SessionId,
            File = sessionPath,
            HostName = record.HostName,
            StartedAt = record.StartedAt,
            EndedAt = record.EndedAt,
            DurationSeconds = record.DurationSeconds,
            Config = record.Config,
            Winners = record.Winners,
            PlayerCount = record.Players.Count,
            MoveCount = record.Moves.Count,
            RoundCount = record.RoundSummaries.Count
        });
        if (history.Count > 200)
            history = history.Take(200).ToList();

        WriteJsonAtomic(HistoryFilePath, history);
        UpdateLeaderboard(record);
        return sessionPath;
    }

    public List<HistorySummary> LoadHistory()
    {
        return ReadJson(HistoryFilePath, new List<HistorySummary>());
    }

    public SessionRecord? LoadSession(string sessionFilePath)
    {
        if (string.IsNullOrWhiteSpace(sessionFilePath) || !File.Exists(sessionFilePath))
            return null;
        return ReadJson<SessionRecord?>(sessionFilePath, null);
    }

    public List<LeaderboardEntry> LoadLeaderboard()
    {
        var dict = ReadJson(LeaderboardFilePath, new Dictionary<string, LeaderboardEntry>());
        return dict.Values
            .OrderByDescending(e => e.MatchesWon)
            .ThenByDescending(e => e.TotalScore)
            .ThenByDescending(e => e.RoundsWon)
            .ToList();
    }

    private void UpdateLeaderboard(SessionRecord record)
    {
        var dict = ReadJson(LeaderboardFilePath, new Dictionary<string, LeaderboardEntry>());
        var winnerIds = record.Winners.Select(w => w.PlayerId).ToHashSet();

        foreach (var p in record.Players)
        {
            if (!dict.TryGetValue(p.Name, out var entry))
            {
                entry = new LeaderboardEntry
                {
                    Name = p.Name,
                    IsBot = p.IsBot
                };
                dict[p.Name] = entry;
            }

            entry.MatchesPlayed++;
            if (record.Status == "match_over" && winnerIds.Contains(p.PlayerId))
                entry.MatchesWon++;

            entry.RoundsWon += p.Wins;
            entry.TotalScore += p.Score;
            entry.TotalGuesses += p.TotalGuesses;
            entry.BestScore = Math.Max(entry.BestScore, p.Score);
        }

        WriteJsonAtomic(LeaderboardFilePath, dict);
    }

    private static T ReadJson<T>(string path, T fallback)
    {
        if (!File.Exists(path)) return fallback;
        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<T>(json, JsonOptions) ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static void WriteJsonAtomic<T>(string path, T data)
    {
        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(data, JsonOptions);
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }
}
