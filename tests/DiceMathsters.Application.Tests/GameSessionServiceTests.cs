using System.Text.Json;
using DiceMathsters.Application.Sessions;
using DiceMathsters.Domain.Game;
using DiceMathsters.Domain.Random;
using DiceMathsters.Domain.Session;
using DiceMathsters.Domain.Time;
using Xunit;

namespace DiceMathsters.Application.Tests
{
    public class GameSessionServiceTests
    {
        // Every round rolls 2,3,4,5,6,10 and targets 9 (7 random values per round).
        private const string Exact = "4+5";
        private const string Near  = "4+6";

        private static FixedRandomProvider Dice() => new(2, 3, 4, 5, 6, 10, 9);

        private static SessionSettings Blitz() =>
            SessionSettings.Blitz with { DiceRules = ValidationRules.SubsetAllowed, Length = GameLength.Rounds(3) };

        private static (GameSessionService Service, ManualClock Clock) NewService(SessionSettings settings, params string[] players)
        {
            var clock   = new ManualClock();
            var service = GameSessionService.Create(settings, Dice(), clock);
            foreach (var id in players)
                Assert.True(service.Handle(new AddPlayerCommand(id, id.ToUpperInvariant())).IsAccepted);
            return (service, clock);
        }

        // ================================================================
        //  Host commands
        // ================================================================

        [Fact]
        public void AddPlayer_ReturnsJoinEvent()
        {
            var (svc, _) = NewService(Blitz());

            var result = svc.Handle(new AddPlayerCommand("ann", "Ann"));

            Assert.Equal(CommandStatus.Accepted, result.Status);
            Assert.Equal(CommandRejection.None, result.Rejection);
            Assert.Equal(new PlayerJoined("ann", "Ann"), Assert.Single(result.Events));
        }

        [Fact]
        public void AddPlayer_DuplicateId_IsRejectedNotThrown()
        {
            var (svc, _) = NewService(Blitz(), "ann");

            var result = svc.Handle(new AddPlayerCommand("ann", "Ann again"));

            Assert.Equal(CommandRejection.InvalidArgument, result.Rejection);
            Assert.NotNull(result.Error);
            Assert.Empty(result.Events);
        }

        [Fact]
        public void AddPlayer_BlankName_IsRejected()
        {
            var (svc, _) = NewService(Blitz());

            Assert.Equal(CommandRejection.InvalidArgument, svc.Handle(new AddPlayerCommand("ann", " ")).Rejection);
        }

        [Fact]
        public void RemovePlayer_Unknown_IsRejected()
        {
            var (svc, _) = NewService(Blitz(), "ann");

            var result = svc.Handle(new RemovePlayerCommand("zed"));

            Assert.Equal(CommandRejection.UnknownPlayer, result.Rejection);
        }

        [Fact]
        public void StartGame_StartsFirstRound()
        {
            var (svc, _) = NewService(Blitz(), "ann");

            var result = svc.Handle(new StartGameCommand());

            Assert.True(result.IsAccepted);
            var started = Assert.IsType<RoundStarted>(Assert.Single(result.Events));
            Assert.Equal(1, started.RoundNumber);
            Assert.Equal(SessionState.RoundActive, svc.Query(s => s.State));
        }

        [Fact]
        public void StartGame_Twice_IsRejectedAsInvalidState()
        {
            var (svc, _) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());

            var result = svc.Handle(new StartGameCommand());

            Assert.Equal(CommandStatus.Rejected, result.Status);
            Assert.Equal(CommandRejection.InvalidState, result.Rejection);
        }

        [Fact]
        public void StartGame_WithNoPlayers_IsRejected()
        {
            var (svc, _) = NewService(Blitz());

            Assert.Equal(CommandRejection.InvalidState, svc.Handle(new StartGameCommand()).Rejection);
        }

        [Fact]
        public void EndRound_NextRound_EndGame_RunTheGame()
        {
            var (svc, _) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());

            Assert.IsType<RoundEnded>(Assert.Single(svc.Handle(new EndRoundCommand()).Events));
            Assert.IsType<RoundStarted>(Assert.Single(svc.Handle(new NextRoundCommand()).Events));

            var end = svc.Handle(new EndGameCommand());

            Assert.Collection(end.Events,
                e => Assert.IsType<RoundEnded>(e),
                e => Assert.IsType<GameFinished>(e));
            Assert.Equal(SessionState.Finished, svc.Query(s => s.State));
        }

        [Fact]
        public void NextRound_DuringRound_IsRejected()
        {
            var (svc, _) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());

            Assert.Equal(CommandRejection.InvalidState, svc.Handle(new NextRoundCommand()).Rejection);
        }

        [Fact]
        public void RejectedCommand_StillReturnsEventsFromTimersThatFellDue()
        {
            var (svc, clock) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());
            clock.Advance(TimeSpan.FromMinutes(2));

            // The timer ends the round first, so ending it again is rejected...
            var result = svc.Handle(new EndRoundCommand());

            // ...but the RoundEnded event from the timer is not lost.
            Assert.Equal(CommandRejection.InvalidState, result.Rejection);
            var ended = Assert.IsType<RoundEnded>(Assert.Single(result.Events));
            Assert.Equal(RoundEndReason.TimerExpired, ended.Result.EndReason);
        }

        [Fact]
        public void Tick_ReturnsDueEvents()
        {
            var (svc, clock) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());
            Assert.Empty(svc.Tick());

            clock.Advance(TimeSpan.FromSeconds(60));

            var message = Assert.Single(svc.Tick());
            Assert.Equal(Audience.Everyone, message.To);
            Assert.IsType<RoundEnded>(message.Event);
        }

        // ================================================================
        //  Player commands
        // ================================================================

        [Fact]
        public void Submit_ReturnsScoredSubmissionAndEvents()
        {
            var (svc, _) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());

            var result = svc.Handle(new SubmitExpressionCommand("ann", Near));

            Assert.True(result.IsAccepted);
            Assert.Equal(PlayerActionStatus.Accepted, result.PlayerStatus);
            Assert.Equal(83, result.Submission!.Result.Score);
            Assert.IsType<PlayerSubmitted>(Assert.Single(result.Events));
        }

        [Fact]
        public void Submit_InvalidExpression_IsAcceptedAndScoresZero()
        {
            var (svc, _) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());

            var result = svc.Handle(new SubmitExpressionCommand("ann", "4 +"));

            Assert.True(result.IsAccepted);
            Assert.Equal(RoundScorer.InvalidScore, result.Submission!.Result.Score);
        }

        [Fact]
        public void Submit_ExactHit_ReportsTargetHit()
        {
            var (svc, _) = NewService(Blitz(), "ann", "bob");
            svc.Handle(new StartGameCommand());

            var result = svc.Handle(new SubmitExpressionCommand("ann", Exact));

            Assert.Collection(result.Events,
                e => Assert.IsType<PlayerSubmitted>(e),
                e => Assert.IsType<TargetHit>(e));
        }

        [Fact]
        public void Submit_BeforeStart_IsRefused()
        {
            var (svc, _) = NewService(Blitz(), "ann");

            var result = svc.Handle(new SubmitExpressionCommand("ann", Exact));

            Assert.Equal(CommandRejection.PlayerActionRefused, result.Rejection);
            Assert.Equal(PlayerActionStatus.RoundNotActive, result.PlayerStatus);
            Assert.Null(result.Submission);
        }

        [Fact]
        public void Submit_UnknownPlayer_IsRejectedAsUnknownPlayer()
        {
            var (svc, _) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());

            var result = svc.Handle(new SubmitExpressionCommand("zed", Exact));

            Assert.Equal(CommandRejection.UnknownPlayer, result.Rejection);
            Assert.Equal(PlayerActionStatus.UnknownPlayer, result.PlayerStatus);
        }

        [Fact]
        public void Submit_NullExpression_IsRejected()
        {
            var (svc, _) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());

            Assert.Equal(CommandRejection.InvalidArgument, svc.Handle(new SubmitExpressionCommand("ann", null!)).Rejection);
        }

        [Fact]
        public void MarkDone_WhenAllowed_LocksInAndCanEndRound()
        {
            var settings = SessionSettings.Classic with { DiceRules = ValidationRules.SubsetAllowed };
            var (svc, _) = NewService(settings, "ann");
            svc.Handle(new StartGameCommand());

            var result = svc.Handle(new MarkDoneCommand("ann"));

            Assert.True(result.IsAccepted);
            Assert.Collection(result.Events,
                e => Assert.IsType<PlayerFinished>(e),
                e => Assert.Equal(RoundEndReason.AllFinished, Assert.IsType<RoundEnded>(e).Result.EndReason));
        }

        [Fact]
        public void MarkDone_WhenNotAllowed_IsRefused()
        {
            var (svc, _) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());

            var result = svc.Handle(new MarkDoneCommand("ann"));

            Assert.Equal(PlayerActionStatus.NotAllowed, result.PlayerStatus);
            Assert.Equal(CommandRejection.PlayerActionRefused, result.Rejection);
        }

        [Fact]
        public void Handle_Null_Throws()
        {
            var (svc, _) = NewService(Blitz());
            Assert.Throws<ArgumentNullException>(() => svc.Handle(null!));
        }

        // ================================================================
        //  Commands as JSON
        // ================================================================

        [Fact]
        public void Commands_RoundTripThroughJson()
        {
            SessionCommand[] commands =
            [
                new AddPlayerCommand("ann", "Ann"),
                new RemovePlayerCommand("ann"),
                new StartGameCommand(),
                new EndRoundCommand(),
                new NextRoundCommand(),
                new EndGameCommand(),
                new TickCommand(),
                new SubmitExpressionCommand("ann", "4+5"),
                new MarkDoneCommand("ann"),
            ];

            foreach (var command in commands)
            {
                var json = JsonSerializer.Serialize<SessionCommand>(command, SessionJson.Options);
                Assert.Equal(command, JsonSerializer.Deserialize<SessionCommand>(json, SessionJson.Options));
            }
        }

        [Fact]
        public void Command_FromClientJson_IsHandled()
        {
            var (svc, _) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());
            const string fromClient = """{ "type": "submitExpression", "playerId": "ann", "expression": "4+5" }""";

            var command = JsonSerializer.Deserialize<SessionCommand>(fromClient, SessionJson.Options)!;
            var result = svc.Handle(command);

            Assert.True(result.IsAccepted);
            Assert.Equal(100, result.Submission!.Result.Score);
        }

        [Fact]
        public void CommandResult_RoundTripsThroughJson()
        {
            var (svc, _) = NewService(Blitz(), "ann");
            svc.Handle(new StartGameCommand());
            var result = svc.Handle(new SubmitExpressionCommand("ann", Near));

            var json = JsonSerializer.Serialize(result, SessionJson.Options);
            var back = JsonSerializer.Deserialize<CommandResult>(json, SessionJson.Options)!;

            Assert.Equal(CommandStatus.Accepted, back.Status);
            Assert.Equal(83, back.Submission!.Result.Score);
            Assert.IsType<PlayerSubmitted>(Assert.Single(back.Events));
            Assert.Equal(3, back.Messages.Count);
            Assert.IsType<SubmissionReceived>(back.Messages.Single(m => m.To.Kind == AudienceKind.OtherPlayers).Event);
            Assert.Contains("\"status\":\"accepted\"", json);
        }

        // ================================================================
        //  Save and restore
        // ================================================================

        [Fact]
        public void ToJson_FromJson_ContinuesTheGame()
        {
            var (svc, clock) = NewService(Blitz(), "ann", "bob");
            svc.Handle(new StartGameCommand());
            svc.Handle(new SubmitExpressionCommand("ann", Near));
            var saved = svc.ToJson();

            var restored = GameSessionService.FromJson(saved, Dice(), clock);
            var result = restored.Handle(new SubmitExpressionCommand("ann", Exact));

            Assert.True(result.IsAccepted);
            Assert.Equal(saved, svc.ToJson());   // the original is untouched
            restored.Handle(new EndRoundCommand());
            var round = restored.Query(s => s.CompletedRounds.Single());
            var ann = round.Players.Single(p => p.PlayerId == "ann");
            Assert.Equal(2, ann.SubmissionCount);
            Assert.Equal(100, ann.Counted!.Result.Score);
        }

        [Fact]
        public void FromJson_Garbage_Throws()
            => Assert.ThrowsAny<JsonException>(() => GameSessionService.FromJson("{}", Dice(), new ManualClock()));

        // ================================================================
        //  Concurrency
        // ================================================================

        [Fact]
        public void Handle_FromManyThreads_LosesNothing()
        {
            var (svc, _) = NewService(Blitz() with { Length = GameLength.OpenEnded });
            const int players = 50;
            for (int i = 0; i < players; i++)
                svc.Handle(new AddPlayerCommand($"p{i}", $"P{i}"));
            svc.Handle(new StartGameCommand());

            Parallel.For(0, players, i =>
            {
                for (int n = 0; n < 5; n++)
                    Assert.True(svc.Handle(new SubmitExpressionCommand($"p{i}", Near)).IsAccepted);
            });

            svc.Handle(new EndRoundCommand());
            var round = svc.Query(s => s.CompletedRounds.Single());
            Assert.All(round.Players, p => Assert.Equal(5, p.SubmissionCount));
        }
    }
}
