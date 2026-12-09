using DiceMathsters.Application.Sessions;
using DiceMathsters.Domain.Game;
using DiceMathsters.Domain.Random;
using DiceMathsters.Domain.Session;
using DiceMathsters.Domain.Time;
using Xunit;

namespace DiceMathsters.Application.Tests
{
    public class EventVisibilityTests
    {
        // Every round rolls 2,3,4,5,6,10 and targets 9.
        private const string Exact = "4+5";
        private const string Near  = "4+6";

        private static (GameSessionService Service, ManualClock Clock) Started(params string[] players)
        {
            var clock = new ManualClock();
            var settings = SessionSettings.Blitz with { DiceRules = ValidationRules.SubsetAllowed, Length = GameLength.Rounds(3) };
            var svc = GameSessionService.Create(settings, new FixedRandomProvider(2, 3, 4, 5, 6, 10, 9), clock);
            foreach (var id in players)
                svc.Handle(new AddPlayerCommand(id, id.ToUpperInvariant()));
            svc.Handle(new StartGameCommand());
            return (svc, clock);
        }

        /// <summary>Everything <paramref name="viewer"/> would receive from <paramref name="messages"/>.</summary>
        private static List<SessionEvent> Received(IEnumerable<SessionMessage> messages, Viewer viewer)
            => messages.Where(m => m.To.Includes(viewer)).Select(m => m.Event).ToList();

        // ================================================================
        //  Routing
        // ================================================================

        [Fact]
        public void Submission_GoesInFullToSubmitterAndHost_AndHiddenToOthers()
        {
            var (svc, _) = Started("ann", "bob");

            var messages = svc.Handle(new SubmitExpressionCommand("ann", Near)).Messages;

            var toAnn  = Assert.IsType<PlayerSubmitted>(Assert.Single(Received(messages, Viewer.Player("ann"))));
            var toHost = Assert.IsType<PlayerSubmitted>(Assert.Single(Received(messages, Viewer.Host)));
            var toBob  = Assert.IsType<SubmissionReceived>(Assert.Single(Received(messages, Viewer.Player("bob"))));
            Assert.Equal(Near, toAnn.Submission.Result.Expression);
            Assert.Equal(Near, toHost.Submission.Result.Expression);
            Assert.Equal("ann", toBob.PlayerId);
        }

        [Fact]
        public void HiddenSubmission_DoesNotContainTheAnswer()
        {
            var (svc, _) = Started("ann", "bob");
            var messages = svc.Handle(new SubmitExpressionCommand("ann", Near)).Messages;

            var toBob = Received(messages, Viewer.Player("bob")).Single();
            var json = SessionJson.Serialize(toBob);

            Assert.DoesNotContain(Near, json);
            Assert.DoesNotContain("score", json);
        }

        [Fact]
        public void EveryViewerGetsEachEventExactlyOnce()
        {
            var (svc, clock) = Started("ann", "bob");
            var results = new List<CommandResult>
            {
                svc.Handle(new SubmitExpressionCommand("ann", Near)),
                svc.Handle(new SubmitExpressionCommand("bob", Exact)),
            };
            clock.Advance(TimeSpan.FromSeconds(3));
            results.Add(svc.Handle(new TickCommand()));
            var messages = results.SelectMany(r => r.Messages).ToList();
            int events = results.Sum(r => r.Events.Count);
            Assert.Equal(4, events);   // two submissions, the target hit, the round ending

            foreach (var viewer in new[] { Viewer.Host, Viewer.Player("ann"), Viewer.Player("bob") })
                Assert.Equal(events, Received(messages, viewer).Count);
        }

        [Fact]
        public void PublicEvents_GoToEveryone()
        {
            var (svc, _) = Started("ann", "bob");

            var messages = svc.Handle(new SubmitExpressionCommand("ann", Exact)).Messages;
            var hit = messages.Single(m => m.Event is TargetHit);

            Assert.Equal(Audience.Everyone, hit.To);
        }

        [Fact]
        public void Route_KeepsEventOrder()
        {
            var (svc, _) = Started("ann", "bob");

            var messages = svc.Handle(new SubmitExpressionCommand("ann", Exact)).Messages;

            Assert.Collection(Received(messages, Viewer.Player("bob")),
                e => Assert.IsType<SubmissionReceived>(e),
                e => Assert.IsType<TargetHit>(e));
        }

        [Fact]
        public void For_ProjectsOneEventForOneViewer()
        {
            var submitted = new PlayerSubmitted("ann",
                new ScoredSubmission(SubmissionResult.Ok("4+5", 9, 100), TimeSpan.FromSeconds(2), 0));

            Assert.Same(submitted, EventVisibility.For(submitted, Viewer.Player("ann")));
            Assert.Same(submitted, EventVisibility.For(submitted, Viewer.Host));
            Assert.Equal(new SubmissionReceived("ann"), EventVisibility.For(submitted, Viewer.Player("bob")));
            Assert.Equal(new PlayerLeft("ann"), EventVisibility.For(new PlayerLeft("ann"), Viewer.Player("bob")));
        }

        [Fact]
        public void Audience_Includes()
        {
            Assert.True(Audience.Everyone.Includes(Viewer.Host));
            Assert.True(Audience.Everyone.Includes(Viewer.Player("ann")));
            Assert.False(Audience.Host.Includes(Viewer.Player("ann")));
            Assert.False(Audience.Player("ann").Includes(Viewer.Host));
            Assert.False(Audience.Player("ann").Includes(Viewer.Player("bob")));
            Assert.False(Audience.OtherPlayers("ann").Includes(Viewer.Player("ann")));
            Assert.False(Audience.OtherPlayers("ann").Includes(Viewer.Host));
            Assert.True(Audience.OtherPlayers("ann").Includes(Viewer.Player("bob")));
        }

        // ================================================================
        //  Catch-up view
        // ================================================================

        [Fact]
        public void View_ForPlayer_ShowsOwnAnswersOnly()
        {
            var (svc, _) = Started("ann", "bob");
            svc.Handle(new SubmitExpressionCommand("ann", Near));
            svc.Handle(new SubmitExpressionCommand("bob", "2+3"));

            var view = svc.GetView(Viewer.Player("bob"));

            var ann = view.Players.Single(p => p.PlayerId == "ann");
            var bob = view.Players.Single(p => p.PlayerId == "bob");
            Assert.Null(ann.Submissions);
            Assert.Equal(1, ann.SubmissionCount);
            Assert.Equal("2+3", Assert.Single(bob.Submissions!).Result.Expression);
            Assert.DoesNotContain(Near, System.Text.Json.JsonSerializer.Serialize(view, SessionJson.Options));
        }

        [Fact]
        public void View_ForHost_ShowsEveryAnswer()
        {
            var (svc, _) = Started("ann", "bob");
            svc.Handle(new SubmitExpressionCommand("ann", Near));

            var view = svc.GetView(Viewer.Host);

            Assert.Equal(Near, view.Players.Single(p => p.PlayerId == "ann").Submissions!.Single().Result.Expression);
            Assert.Empty(view.Players.Single(p => p.PlayerId == "bob").Submissions!);
        }

        [Fact]
        public void View_HasEverythingNeededToRejoinMidRound()
        {
            var (svc, clock) = Started("ann");
            clock.Advance(TimeSpan.FromSeconds(30));

            var view = svc.GetView(Viewer.Player("ann"));

            Assert.Equal(SessionState.RoundActive, view.State);
            Assert.Equal(1, view.RoundNumber);
            Assert.Equal(9, view.CurrentRound!.Target);
            Assert.Equal(new ManualClock().UtcNow + TimeSpan.FromSeconds(60), view.RoundEndsAt);
            Assert.Equal(10, view.AvailableSpeedBonus);   // half of 20, half the time left
            Assert.True(view.Players.Single().InCurrentRound);
        }

        [Fact]
        public void View_LateJoiner_IsNotInCurrentRound()
        {
            var (svc, _) = Started("ann");
            svc.Handle(new AddPlayerCommand("dan", "Dan"));

            var dan = svc.GetView(Viewer.Player("dan")).Players.Single(p => p.PlayerId == "dan");

            Assert.False(dan.InCurrentRound);
            Assert.Null(dan.Submissions);
        }

        [Fact]
        public void View_InReview_HasResultsAndStandings()
        {
            var (svc, _) = Started("ann", "bob");
            svc.Handle(new SubmitExpressionCommand("ann", Exact));
            svc.Handle(new EndRoundCommand());

            var view = svc.GetView(Viewer.Player("bob"));

            Assert.Equal(SessionState.RoundReview, view.State);
            Assert.Null(view.CurrentRound);
            Assert.Single(view.CompletedRounds);
            Assert.Equal("ann", view.Standings[0].PlayerId);
            Assert.All(view.Players, p => Assert.False(p.InCurrentRound));
        }
    }
}
