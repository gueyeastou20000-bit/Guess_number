using System.Diagnostics;
using GuessNumber.Core.Models;

namespace GuessNumber.Core.Engine;

/// <summary>
/// Moteur du jeu Guess the Number : bornes dynamiques [CurrentMin, CurrentMax]
/// et nombre secret mobile à l'intérieur des bornes définies par les choix.
/// </summary>
public sealed class GuessGameEngine
{
    private readonly Random _rng;
    private readonly Stopwatch _stopwatch = new();
    private int _secretNumber;
    private int _initialSecretOfRound;
    private int _currentTurnIndex;

    public GameConfig Config { get; private set; }
    public string SessionId { get; private set; } = Guid.NewGuid().ToString("N")[..8];
    public string? StartedAt { get; private set; }
    public string? EndedAt { get; private set; }
    public string Status { get; set; } = "lobby";

    public int CurrentRound { get; private set; }
    public int TurnNumber { get; private set; }
    public int CurrentMin { get; private set; }
    public int CurrentMax { get; private set; }
    public string? RoundWinnerId { get; private set; }

    public List<PlayerState> Players { get; private set; } = [];
    public List<MoveRecord> Moves { get; } = [];
    public List<RoundSummary> RoundSummaries { get; } = [];

    public GuessGameEngine(GameConfig? config = null, Random? rng = null)
    {
        Config = config?.Clone() ?? new GameConfig();
        Config.Validate();
        _rng = rng ?? new Random();
        CurrentMin = Config.InitialMin;
        CurrentMax = Config.InitialMax;
    }

    public void UpdateConfig(GameConfig newConfig)
    {
        if (Status != "lobby")
            throw new InvalidOperationException("Impossible de modifier les règles pendant une partie.");
        newConfig.Validate();
        Config = newConfig.Clone();
        CurrentMin = Config.InitialMin;
        CurrentMax = Config.InitialMax;
    }

    public PlayerState AddPlayer(
        string name,
        bool isHost = false,
        bool isBot = false,
        BotStrategy botStrategy = BotStrategy.Binary)
    {
        if (Players.Count >= Config.MaxPlayers)
            throw new InvalidOperationException($"La salle est pleine ({Config.MaxPlayers} joueurs maximum).");

        var cleanName = string.IsNullOrWhiteSpace(name) ? "Joueur" : name.Trim();
        var existing = Players.Select(p => p.Name.ToLowerInvariant()).ToHashSet();
        var candidate = cleanName;
        var suffix = 2;
        while (existing.Contains(candidate.ToLowerInvariant()))
        {
            candidate = $"{cleanName}_{suffix}";
            suffix++;
        }

        var player = new PlayerState
        {
            PlayerId = Guid.NewGuid().ToString("N")[..8],
            Name = candidate,
            IsHost = isHost,
            IsBot = isBot,
            BotStrategy = botStrategy,
            Connected = true
        };
        Players.Add(player);
        return player;
    }

    public PlayerState? RemovePlayer(string playerId)
    {
        var idx = Players.FindIndex(p => p.PlayerId == playerId);
        if (idx < 0) return null;

        var player = Players[idx];
        if (Status == "lobby")
        {
            Players.RemoveAt(idx);
            return player;
        }

        player.Connected = false;
        if (Status == "playing")
        {
            if (ActivePlayers().Count == 0)
            {
                Status = "match_over";
                EndedAt = DateTimeOffset.UtcNow.ToString("O");
                _stopwatch.Stop();
            }
            else if (CurrentTurnPlayer()?.PlayerId == playerId)
            {
                AdvanceTurn();
            }
        }
        return player;
    }

    public List<PlayerState> ActivePlayers() => Players.Where(p => p.Connected).ToList();

    public PlayerState? GetPlayer(string playerId) => Players.FirstOrDefault(p => p.PlayerId == playerId);

    public PlayerState? CurrentTurnPlayer()
    {
        if (Status != "playing" || Players.Count == 0)
            return null;

        if (_currentTurnIndex >= 0 && _currentTurnIndex < Players.Count && Players[_currentTurnIndex].Connected)
            return Players[_currentTurnIndex];

        for (var i = 0; i < Players.Count; i++)
        {
            if (Players[i].Connected)
            {
                _currentTurnIndex = i;
                return Players[i];
            }
        }
        return null;
    }

    public void StartMatch()
    {
        if (ActivePlayers().Count < 2)
            throw new InvalidOperationException("Il faut au moins 2 joueurs connectés (ou bots) pour démarrer.");

        Config.Validate();
        SessionId = Guid.NewGuid().ToString("N")[..8];
        StartedAt = DateTimeOffset.UtcNow.ToString("O");
        EndedAt = null;
        _stopwatch.Restart();

        CurrentRound = 0;
        Moves.Clear();
        RoundSummaries.Clear();
        foreach (var p in Players)
        {
            p.Score = 0;
            p.Wins = 0;
            p.RoundGuesses = 0;
            p.TotalGuesses = 0;
        }

        StartNextRound();
    }

    public void StartNextRound()
    {
        if (CurrentRound >= Config.MaxRounds)
        {
            Status = "match_over";
            EndedAt = DateTimeOffset.UtcNow.ToString("O");
            _stopwatch.Stop();
            return;
        }

        CurrentRound++;
        TurnNumber = 0;
        CurrentMin = Config.InitialMin;
        CurrentMax = Config.InitialMax;
        _secretNumber = _rng.Next(CurrentMin, CurrentMax + 1);
        _initialSecretOfRound = _secretNumber;
        RoundWinnerId = null;
        Status = "playing";

        foreach (var p in Players)
            p.RoundGuesses = 0;

        var activeIndices = Players
            .Select((p, idx) => (p, idx))
            .Where(t => t.p.Connected)
            .Select(t => t.idx)
            .ToList();

        if (activeIndices.Count == 0)
        {
            Status = "match_over";
            EndedAt = DateTimeOffset.UtcNow.ToString("O");
            _stopwatch.Stop();
            return;
        }

        _currentTurnIndex = activeIndices[(CurrentRound - 1) % activeIndices.Count];
    }

    public MoveRecord SubmitGuess(string playerId, int guess)
    {
        if (Status != "playing")
            throw new InvalidOperationException("Aucune manche n'est actuellement en cours.");

        var turnPlayer = CurrentTurnPlayer();
        if (turnPlayer is null || turnPlayer.PlayerId != playerId)
            throw new InvalidOperationException("Ce n'est pas votre tour.");

        if (guess < CurrentMin || guess > CurrentMax)
            throw new ArgumentOutOfRangeException(
                nameof(guess),
                $"Votre choix ({guess}) doit être compris dans les bornes [{CurrentMin}, {CurrentMax}].");

        TurnNumber++;
        turnPlayer.RoundGuesses++;
        turnPlayer.TotalGuesses++;

        var boundsBefore = new[] { CurrentMin, CurrentMax };
        var secretBefore = _secretNumber;
        var nowIso = DateTimeOffset.UtcNow.ToString("O");

        if (guess == secretBefore)
        {
            CurrentMin = guess;
            CurrentMax = guess;
            RoundWinnerId = turnPlayer.PlayerId;
            turnPlayer.Wins++;
            var bonus = Math.Max(10, 100 - (turnPlayer.RoundGuesses - 1) * 10);
            turnPlayer.Score += bonus;

            var winRecord = new MoveRecord
            {
                RoundNumber = CurrentRound,
                TurnNumber = TurnNumber,
                PlayerId = turnPlayer.PlayerId,
                PlayerName = turnPlayer.Name,
                IsBot = turnPlayer.IsBot,
                Guess = guess,
                Outcome = "trouve",
                SecretBefore = secretBefore,
                SecretAfter = secretBefore,
                BoundsBefore = boundsBefore,
                BoundsAfter = [guess, guess],
                Timestamp = nowIso
            };
            Moves.Add(winRecord);
            FinalizeRound(turnPlayer);
            return winRecord;
        }

        string outcome;
        int newMin;
        int newMax;
        if (guess < secretBefore)
        {
            outcome = "trop_petit";
            newMin = Math.Max(CurrentMin, guess + 1);
            newMax = CurrentMax;
        }
        else
        {
            outcome = "trop_grand";
            newMin = CurrentMin;
            newMax = Math.Min(CurrentMax, guess - 1);
        }

        if (newMin > newMax)
            newMin = newMax;

        CurrentMin = newMin;
        CurrentMax = newMax;
        _secretNumber = MoveSecret(newMin, newMax);

        var record = new MoveRecord
        {
            RoundNumber = CurrentRound,
            TurnNumber = TurnNumber,
            PlayerId = turnPlayer.PlayerId,
            PlayerName = turnPlayer.Name,
            IsBot = turnPlayer.IsBot,
            Guess = guess,
            Outcome = outcome,
            SecretBefore = secretBefore,
            SecretAfter = _secretNumber,
            BoundsBefore = boundsBefore,
            BoundsAfter = [CurrentMin, CurrentMax],
            Timestamp = nowIso
        };
        Moves.Add(record);
        AdvanceTurn();
        return record;
    }

    public MoveRecord? HandleTimeout()
    {
        if (Status != "playing")
            return null;

        var turnPlayer = CurrentTurnPlayer();
        if (turnPlayer is null)
            return null;

        TurnNumber++;
        var boundsBefore = new[] { CurrentMin, CurrentMax };
        var secretBefore = _secretNumber;
        _secretNumber = MoveSecret(CurrentMin, CurrentMax);

        var record = new MoveRecord
        {
            RoundNumber = CurrentRound,
            TurnNumber = TurnNumber,
            PlayerId = turnPlayer.PlayerId,
            PlayerName = turnPlayer.Name,
            IsBot = turnPlayer.IsBot,
            Guess = null,
            Outcome = "timeout",
            SecretBefore = secretBefore,
            SecretAfter = _secretNumber,
            BoundsBefore = boundsBefore,
            BoundsAfter = [CurrentMin, CurrentMax],
            Timestamp = DateTimeOffset.UtcNow.ToString("O")
        };
        Moves.Add(record);
        AdvanceTurn();
        return record;
    }

    public int ChooseBotGuess(PlayerState bot)
    {
        if (CurrentMin >= CurrentMax)
            return CurrentMin;

        if (bot.BotStrategy == BotStrategy.Random)
            return _rng.Next(CurrentMin, CurrentMax + 1);

        var mid = (CurrentMin + CurrentMax) / 2;
        var span = CurrentMax - CurrentMin;
        if (span >= 8)
        {
            var jitterRange = Math.Max(1, span / 10);
            var jitter = _rng.Next(-jitterRange, jitterRange + 1);
            return Math.Clamp(mid + jitter, CurrentMin, CurrentMax);
        }
        return mid;
    }

    public List<PlayerState> GetMatchWinners()
    {
        if (Players.Count == 0) return [];
        var ordered = Players
            .OrderByDescending(p => p.Score)
            .ThenByDescending(p => p.Wins)
            .ThenBy(p => p.TotalGuesses)
            .ToList();
        var top = ordered[0];
        return ordered.Where(p => p.Score == top.Score && p.Wins == top.Wins).ToList();
    }

    public PublicGameState ToPublicState(bool revealSecret = false)
    {
        var turnPlayer = CurrentTurnPlayer();
        var roundMoves = Moves
            .Where(m => m.RoundNumber == CurrentRound)
            .TakeLast(25)
            .Select(m => m.ToPublic())
            .ToList();

        var state = new PublicGameState
        {
            SessionId = SessionId,
            Status = Status,
            Config = Config.Clone(),
            CurrentRound = CurrentRound,
            TurnNumber = TurnNumber,
            CurrentMin = CurrentMin,
            CurrentMax = CurrentMax,
            CurrentTurnPlayerId = turnPlayer?.PlayerId,
            CurrentTurnPlayerName = turnPlayer?.Name,
            RoundWinnerId = RoundWinnerId,
            Players = Players.Select(p => p.Clone()).ToList(),
            RoundMoves = roundMoves,
            RoundSummaries = [.. RoundSummaries]
        };

        if (revealSecret || Status is "round_over" or "match_over")
        {
            state.SecretNumber = _secretNumber;
            state.InitialSecretOfRound = _initialSecretOfRound;
        }
        return state;
    }

    public SessionRecord ToSessionRecord(string hostName = "")
    {
        var winners = GetMatchWinners()
            .Select(w => new WinnerInfo
            {
                PlayerId = w.PlayerId,
                Name = w.Name,
                Score = w.Score,
                Wins = w.Wins
            })
            .ToList();

        return new SessionRecord
        {
            SessionId = SessionId,
            HostName = hostName,
            StartedAt = StartedAt ?? DateTimeOffset.UtcNow.ToString("O"),
            EndedAt = EndedAt ?? DateTimeOffset.UtcNow.ToString("O"),
            DurationSeconds = Math.Round(_stopwatch.Elapsed.TotalSeconds, 2),
            Status = Status,
            Config = Config.Clone(),
            Winners = winners,
            Players = Players.Select(p => p.Clone()).ToList(),
            RoundSummaries = [.. RoundSummaries],
            Moves = [.. Moves]
        };
    }

    private int MoveSecret(int newMin, int newMax)
    {
        if (newMin >= newMax)
            return newMin;

        return Config.MoveMode switch
        {
            MoveMode.Fixed => Math.Clamp(_secretNumber, newMin, newMax),
            MoveMode.ShiftInBounds => Math.Clamp(
                _secretNumber + _rng.Next(-Config.ShiftStep, Config.ShiftStep + 1),
                newMin,
                newMax),
            _ => _rng.Next(newMin, newMax + 1)
        };
    }

    private void AdvanceTurn()
    {
        if (Players.Count == 0) return;
        var n = Players.Count;
        for (var offset = 1; offset <= n; offset++)
        {
            var idx = (_currentTurnIndex + offset) % n;
            if (Players[idx].Connected)
            {
                _currentTurnIndex = idx;
                return;
            }
        }
    }

    private void FinalizeRound(PlayerState winner)
    {
        var totalTurns = Moves.Count(m => m.RoundNumber == CurrentRound);
        RoundSummaries.Add(new RoundSummary
        {
            RoundNumber = CurrentRound,
            WinnerId = winner.PlayerId,
            WinnerName = winner.Name,
            WinningNumber = _secretNumber,
            InitialSecret = _initialSecretOfRound,
            TotalTurns = totalTurns
        });

        if (CurrentRound >= Config.MaxRounds)
        {
            Status = "match_over";
            EndedAt = DateTimeOffset.UtcNow.ToString("O");
            _stopwatch.Stop();
        }
        else
        {
            Status = "round_over";
        }
    }
}
