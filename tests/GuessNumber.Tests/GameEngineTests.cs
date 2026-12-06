using GuessNumber.Core.Engine;
using GuessNumber.Core.Models;

namespace GuessNumber.Tests;

public class GameEngineTests
{
    [Fact]
    public void BoundsNarrow_And_MovingSecretStaysInsideBounds()
    {
        var cfg = new GameConfig
        {
            InitialMin = 1,
            InitialMax = 100,
            MoveMode = MoveMode.RandomInBounds,
            MaxRounds = 1
        };
        var engine = new GuessGameEngine(cfg, new Random(42));
        var p1 = engine.AddPlayer("Alice", isHost: true);
        var p2 = engine.AddPlayer("Bob");
        engine.StartMatch();

        Assert.Equal("playing", engine.Status);
        var turns = 0;

        while (engine.Status == "playing")
        {
            var current = engine.CurrentTurnPlayer();
            Assert.NotNull(current);

            var guess = (engine.CurrentMin + engine.CurrentMax) / 2;
            var record = engine.SubmitGuess(current!.PlayerId, guess);
            turns++;
            Assert.True(turns <= 100);

            Assert.InRange(record.SecretAfter, record.BoundsAfter[0], record.BoundsAfter[1]);
            if (record.Outcome == "trop_petit")
                Assert.Equal(guess + 1, record.BoundsAfter[0]);
            else if (record.Outcome == "trop_grand")
                Assert.Equal(guess - 1, record.BoundsAfter[1]);
        }

        Assert.Equal("match_over", engine.Status);
        Assert.Contains(engine.RoundWinnerId, new[] { p1.PlayerId, p2.PlayerId });
    }

    [Fact]
    public void OutOfBoundsGuess_ThrowsArgumentOutOfRangeException()
    {
        var cfg = new GameConfig { InitialMin = 10, InitialMax = 50, MoveMode = MoveMode.Fixed, MaxRounds = 1 };
        var engine = new GuessGameEngine(cfg, new Random(7));
        var p1 = engine.AddPlayer("Alice", isHost: true);
        engine.AddPlayer("Bob");
        engine.StartMatch();

        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SubmitGuess(p1.PlayerId, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.SubmitGuess(p1.PlayerId, 99));
    }

    [Fact]
    public void WrongTurn_ThrowsInvalidOperationException()
    {
        var cfg = new GameConfig { InitialMin = 1, InitialMax = 20, MaxRounds = 1 };
        var engine = new GuessGameEngine(cfg, new Random(3));
        engine.AddPlayer("Alice", isHost: true);
        var p2 = engine.AddPlayer("Bob");
        engine.StartMatch();

        Assert.Throws<InvalidOperationException>(() => engine.SubmitGuess(p2.PlayerId, 10));
    }

    [Fact]
    public void ShiftMode_And_Timeout_AdvanceTurnAndKeepSecretInBounds()
    {
        var cfg = new GameConfig
        {
            InitialMin = 1,
            InitialMax = 30,
            MoveMode = MoveMode.ShiftInBounds,
            ShiftStep = 5,
            MaxRounds = 2
        };
        var engine = new GuessGameEngine(cfg, new Random(11));
        engine.AddPlayer("Hôte", isHost: true);
        var bot = engine.AddPlayer("Bot", isBot: true, botStrategy: BotStrategy.Binary);
        engine.StartMatch();

        var rec = engine.HandleTimeout();
        Assert.NotNull(rec);
        Assert.Equal("timeout", rec!.Outcome);
        Assert.Equal(bot.PlayerId, engine.CurrentTurnPlayer()?.PlayerId);
        Assert.InRange(rec.SecretAfter, engine.CurrentMin, engine.CurrentMax);
    }
}
