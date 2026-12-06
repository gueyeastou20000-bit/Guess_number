using System.Text.Json.Serialization;

namespace GuessNumber.Core.Models;

/// <summary>
/// Modes de déplacement du nombre secret après chaque proposition erronée.
/// </summary>
public enum MoveMode
{
    RandomInBounds,
    ShiftInBounds,
    Fixed
}

public static class MoveModeExtensions
{
    public static string ToLabel(this MoveMode mode) => mode switch
    {
        MoveMode.RandomInBounds => "Aléatoire dans les bornes [min, max]",
        MoveMode.ShiftInBounds => "Décalage progressif (±pas) dans les bornes",
        MoveMode.Fixed => "Classique (nombre fixe)",
        _ => mode.ToString()
    };
}

/// <summary>
/// Stratégie utilisée par les joueurs IA.
/// </summary>
public enum BotStrategy
{
    Binary,
    Random
}

public sealed class GameConfig
{
    public int InitialMin { get; set; } = 1;
    public int InitialMax { get; set; } = 100;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MoveMode MoveMode { get; set; } = MoveMode.RandomInBounds;

    public int ShiftStep { get; set; } = 10;
    public int MaxRounds { get; set; } = 3;
    public int TurnTimeoutSeconds { get; set; } = 25;
    public int MaxPlayers { get; set; } = 8;

    public void Validate()
    {
        if (InitialMin >= InitialMax)
            throw new ArgumentException("La borne minimale doit être strictement inférieure à la borne maximale.");
        if (InitialMax - InitialMin < 2)
            throw new ArgumentException("L'intervalle initial doit contenir au moins 3 nombres.");

        ShiftStep = Math.Max(1, ShiftStep);
        MaxRounds = Math.Clamp(MaxRounds, 1, 20);
        TurnTimeoutSeconds = Math.Clamp(TurnTimeoutSeconds, 0, 120);
        MaxPlayers = Math.Clamp(MaxPlayers, 2, 16);
    }

    public GameConfig Clone() => new()
    {
        InitialMin = InitialMin,
        InitialMax = InitialMax,
        MoveMode = MoveMode,
        ShiftStep = ShiftStep,
        MaxRounds = MaxRounds,
        TurnTimeoutSeconds = TurnTimeoutSeconds,
        MaxPlayers = MaxPlayers
    };
}

public sealed class PlayerState
{
    public string PlayerId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsHost { get; set; }
    public bool IsBot { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public BotStrategy BotStrategy { get; set; } = BotStrategy.Binary;

    public bool Connected { get; set; } = true;
    public int Score { get; set; }
    public int Wins { get; set; }
    public int RoundGuesses { get; set; }
    public int TotalGuesses { get; set; }

    public PlayerState Clone() => new()
    {
        PlayerId = PlayerId,
        Name = Name,
        IsHost = IsHost,
        IsBot = IsBot,
        BotStrategy = BotStrategy,
        Connected = Connected,
        Score = Score,
        Wins = Wins,
        RoundGuesses = RoundGuesses,
        TotalGuesses = TotalGuesses
    };
}

public sealed class PublicMoveInfo
{
    public int RoundNumber { get; set; }
    public int TurnNumber { get; set; }
    public string PlayerId { get; set; } = string.Empty;
    public string PlayerName { get; set; } = string.Empty;
    public bool IsBot { get; set; }
    public int? Guess { get; set; }
    public string Outcome { get; set; } = string.Empty; // "trop_petit" | "trop_grand" | "trouve" | "timeout"
    public int[] BoundsBefore { get; set; } = new int[2];
    public int[] BoundsAfter { get; set; } = new int[2];
    public string Timestamp { get; set; } = string.Empty;
}

public sealed class MoveRecord
{
    public int RoundNumber { get; set; }
    public int TurnNumber { get; set; }
    public string PlayerId { get; set; } = string.Empty;
    public string PlayerName { get; set; } = string.Empty;
    public bool IsBot { get; set; }
    public int? Guess { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public int SecretBefore { get; set; }
    public int SecretAfter { get; set; }
    public int[] BoundsBefore { get; set; } = new int[2];
    public int[] BoundsAfter { get; set; } = new int[2];
    public string Timestamp { get; set; } = string.Empty;

    public PublicMoveInfo ToPublic() => new()
    {
        RoundNumber = RoundNumber,
        TurnNumber = TurnNumber,
        PlayerId = PlayerId,
        PlayerName = PlayerName,
        IsBot = IsBot,
        Guess = Guess,
        Outcome = Outcome,
        BoundsBefore = [.. BoundsBefore],
        BoundsAfter = [.. BoundsAfter],
        Timestamp = Timestamp
    };
}

public sealed class RoundSummary
{
    public int RoundNumber { get; set; }
    public string WinnerId { get; set; } = string.Empty;
    public string WinnerName { get; set; } = string.Empty;
    public int WinningNumber { get; set; }
    public int InitialSecret { get; set; }
    public int TotalTurns { get; set; }
}

public sealed class PublicGameState
{
    public string SessionId { get; set; } = string.Empty;
    public string Status { get; set; } = "lobby"; // "lobby" | "playing" | "round_over" | "match_over"
    public GameConfig Config { get; set; } = new();
    public int CurrentRound { get; set; }
    public int TurnNumber { get; set; }
    public int CurrentMin { get; set; }
    public int CurrentMax { get; set; }
    public string? CurrentTurnPlayerId { get; set; }
    public string? CurrentTurnPlayerName { get; set; }
    public string? RoundWinnerId { get; set; }
    public List<PlayerState> Players { get; set; } = [];
    public List<PublicMoveInfo> RoundMoves { get; set; } = [];
    public List<RoundSummary> RoundSummaries { get; set; } = [];
    public int? SecretNumber { get; set; }
    public int? InitialSecretOfRound { get; set; }
    public double? TurnRemainingSeconds { get; set; }
    public string? LastSavedPath { get; set; }
}

public sealed class WinnerInfo
{
    public string PlayerId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Score { get; set; }
    public int Wins { get; set; }
}

public sealed class SessionRecord
{
    public string SessionId { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public string StartedAt { get; set; } = string.Empty;
    public string EndedAt { get; set; } = string.Empty;
    public double DurationSeconds { get; set; }
    public string Status { get; set; } = string.Empty;
    public GameConfig Config { get; set; } = new();
    public List<WinnerInfo> Winners { get; set; } = [];
    public List<PlayerState> Players { get; set; } = [];
    public List<RoundSummary> RoundSummaries { get; set; } = [];
    public List<MoveRecord> Moves { get; set; } = [];
}

public sealed class HistorySummary
{
    public string SessionId { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public string StartedAt { get; set; } = string.Empty;
    public string EndedAt { get; set; } = string.Empty;
    public double DurationSeconds { get; set; }
    public GameConfig Config { get; set; } = new();
    public List<WinnerInfo> Winners { get; set; } = [];
    public int PlayerCount { get; set; }
    public int MoveCount { get; set; }
    public int RoundCount { get; set; }
}

public sealed class LeaderboardEntry
{
    public string Name { get; set; } = string.Empty;
    public bool IsBot { get; set; }
    public int MatchesPlayed { get; set; }
    public int MatchesWon { get; set; }
    public int RoundsWon { get; set; }
    public int TotalScore { get; set; }
    public int TotalGuesses { get; set; }
    public int BestScore { get; set; }
}
