using System;
using System.Linq;
using DiceMathsters.Domain.Game;
using DiceMathsters.Domain.Random;
using DiceMathsters.Domain.Session;
using DiceMathsters.Domain.Time;
using Xunit;

namespace DiceMathsters.Domain.Tests.Session
{
    public class GameSessionTests
    {
        // Every round rolls D4=2, D6=3, D8=4, D10=5, D12=6, D20=10 and picks target 9
        // (Standard difficulty gives a target range of [2, 9] for these dice).
        private const int Target = 9;
        private const string Exact = "4+5";      // 9   -> score 100
        private const string Near  = "4+6";      // 10  -> score 83
        private const string Far   = "2+3";      // 5   -> lower score

        private static FixedRandomProvider Dice() => new(2, 3, 4, 5, 6, 10, Target);

        private static SessionSettings Base(SessionSettings preset) =>
            preset with { DiceRules = ValidationRules.SubsetAllowed, Length = GameLength.Rounds(3) };

        private static (GameSession Session, ManualClock Clock) NewSession(SessionSettings settings, params string[] players)
        {
            var clock   = new ManualClock();
            var session = new GameSession(settings, Dice(), clock);
            foreach (var id in players)
                session.AddPlayer(id, id.ToUpperInvariant());
            return (session, clock);
        }

        private static RoundResult LastRound(GameSession s) => s.CompletedRounds[^1];

        private static RoundPlayerResult ResultFor(GameSession s, string playerId) =>
            LastRound(s).Players.Single(p => p.PlayerId == playerId);

        // ================================================================
        //  Settings
        // ================================================================

        [Fact]
        public void Presets_AreValid()
        {
            SessionSettings.Blitz.Validate();
            SessionSettings.SelfPaced.Validate();
            SessionSettings.Classic.Validate();
        }

        [Fact]
        public void Settings_DoneButtonWithSingleSubmission_IsRejected()
        {
            var settings = SessionSettings.SelfPaced with { AllowDoneButton = true };
            Assert.Throws<ArgumentException>(settings.Validate);
        }

        [Fact]
        public void Settings_EndWhenAllFinishedWithResubmitsButNoDoneButton_IsRejected()
        {
            var settings = SessionSettings.Classic with { AllowDoneButton = false };
            Assert.Throws<ArgumentException>(settings.Validate);
        }

        [Fact]
        public void Settings_SpeedBonusWithoutTimer_IsRejected()
        {
            var settings = SessionSettings.Blitz with { RoundDuration = null };
            Assert.Throws<ArgumentException>(settings.Validate);
        }

        [Fact]
        public void Session_WithInvalidSettings_Throws()
        {
            var settings = SessionSettings.Blitz with { RoundDuration = null };
            Assert.Throws<ArgumentException>(() => new GameSession(settings, Dice(), new ManualClock()));
        }

        [Theory]
        [InlineData(89, 60, 0)]   // below the threshold: no bonus at all (cliff)
        [InlineData(90, 60, 20)]  // at the threshold with all time left: full bonus
        [InlineData(100, 30, 10)] // half the time left: half the bonus
        [InlineData(100, 0, 0)]   // no time left: nothing
        public void SpeedBonus_IsAccuracyGatedAndDecays(int score, int secondsLeft, int expected)
        {
            var bonus = new SpeedBonusSettings(scoreThreshold: 90, maxBonus: 20);

            Assert.Equal(expected, bonus.BonusFor(score, TimeSpan.FromSeconds(secondsLeft), TimeSpan.FromSeconds(60)));
        }

        // ================================================================
        //  Lifecycle
        // ================================================================

        [Fact]
        public void NewSession_StartsInLobby()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic));

            Assert.Equal(SessionState.Lobby, s.State);
            Assert.Equal(0, s.RoundNumber);
            Assert.Null(s.CurrentRound);
        }

        [Fact]
        public void Start_WithNoPlayers_Throws()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic));
            Assert.Throws<InvalidOperationException>(s.Start);
        }

        [Fact]
        public void Start_BeginsFirstRound()
        {
            var (s, clock) = NewSession(Base(SessionSettings.Classic), "ann");
            s.TakeEvents();

            s.Start();

            Assert.Equal(SessionState.RoundActive, s.State);
            Assert.Equal(1, s.RoundNumber);
            Assert.Equal(Target, s.CurrentRound!.Target);
            Assert.Equal(clock.UtcNow + TimeSpan.FromSeconds(90), s.RoundEndsAt);

            var started = Assert.IsType<RoundStarted>(Assert.Single(s.TakeEvents()));
            Assert.Equal(1, started.RoundNumber);
            Assert.Equal(s.RoundEndsAt, started.EndsAt);
        }

        [Fact]
        public void Start_Twice_Throws()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            s.Start();
            Assert.Throws<InvalidOperationException>(s.Start);
        }

        [Fact]
        public void TakeEvents_ClearsTheQueue()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");

            Assert.Single(s.TakeEvents());
            Assert.Empty(s.TakeEvents());
        }

        // ================================================================
        //  Submissions
        // ================================================================

        [Fact]
        public void Submit_ExactAnswer_ScoresMax()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            s.Start();

            var outcome = s.Submit("ann", Exact);

            Assert.Equal(PlayerActionStatus.Accepted, outcome.Status);
            Assert.Equal(RoundScorer.MaxScore, outcome.Submission!.Result.Score);
        }

        [Fact]
        public void Submit_InvalidExpression_IsAcceptedAndScoresZero()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            s.Start();

            var outcome = s.Submit("ann", "4 +");

            Assert.Equal(PlayerActionStatus.Accepted, outcome.Status);
            Assert.False(outcome.Submission!.Result.IsValid);
            Assert.Equal(0, outcome.Submission.Total);
        }

        [Fact]
        public void Submit_SinglePolicy_SecondSubmissionIsRejected()
        {
            var (s, _) = NewSession(Base(SessionSettings.SelfPaced), "ann", "bob");
            s.Start();

            s.Submit("ann", Far);

            Assert.Equal(PlayerActionStatus.AlreadyFinished, s.Submit("ann", Exact).Status);
        }

        [Fact]
        public void Submit_BestCounts_KeepsHighestTotal()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            s.Start();

            s.Submit("ann", Near);
            s.Submit("ann", Exact);
            s.Submit("ann", Far);
            s.EndRound();

            Assert.Equal(RoundScorer.MaxScore, ResultFor(s, "ann").Counted!.Result.Score);
            Assert.Equal(3, ResultFor(s, "ann").SubmissionCount);
        }

        [Fact]
        public void Submit_LastCounts_KeepsMostRecent()
        {
            var settings = Base(SessionSettings.Classic) with { Submissions = SubmissionPolicy.LastCounts };
            var (s, _) = NewSession(settings, "ann");
            s.Start();

            s.Submit("ann", Exact);
            s.Submit("ann", Far);
            s.EndRound();

            Assert.Equal(5, ResultFor(s, "ann").Counted!.Result.Value);
        }

        [Fact]
        public void Submit_UnknownPlayer_IsRejected()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            s.Start();

            Assert.Equal(PlayerActionStatus.UnknownPlayer, s.Submit("zed", Exact).Status);
        }

        [Fact]
        public void Submit_BeforeStart_IsRejected()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");

            Assert.Equal(PlayerActionStatus.RoundNotActive, s.Submit("ann", Exact).Status);
        }

        [Fact]
        public void LateJoiner_PlaysFromNextRound()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            s.Start();
            s.AddPlayer("bob", "Bob");

            Assert.Equal(PlayerActionStatus.NotInRound, s.Submit("bob", Exact).Status);

            s.EndRound();
            s.NextRound();

            Assert.Equal(PlayerActionStatus.Accepted, s.Submit("bob", Exact).Status);
        }

        [Fact]
        public void Submit_AfterTimerRunsOut_IsRejected_EvenWithoutTick()
        {
            var (s, clock) = NewSession(Base(SessionSettings.Classic), "ann");
            s.Start();

            clock.Advance(TimeSpan.FromSeconds(90));

            Assert.Equal(PlayerActionStatus.RoundNotActive, s.Submit("ann", Exact).Status);
            Assert.Equal(RoundEndReason.TimerExpired, LastRound(s).EndReason);
        }

        [Fact]
        public void MarkDone_WhenNotAllowed_IsRejected()
        {
            var (s, _) = NewSession(Base(SessionSettings.Blitz), "ann");
            s.Start();

            Assert.Equal(PlayerActionStatus.NotAllowed, s.MarkDone("ann"));
        }

        [Fact]
        public void MarkDone_LocksInAnswer()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann", "bob");
            s.Start();

            s.Submit("ann", Near);
            Assert.Equal(PlayerActionStatus.Accepted, s.MarkDone("ann"));

            Assert.Equal(PlayerActionStatus.AlreadyFinished, s.Submit("ann", Exact).Status);
        }

        // ================================================================
        //  Round end conditions
        // ================================================================

        [Fact]
        public void Tick_AfterTimer_EndsRound()
        {
            var (s, clock) = NewSession(Base(SessionSettings.Classic), "ann");
            s.Start();

            clock.Advance(TimeSpan.FromSeconds(89));
            s.Tick();
            Assert.Equal(SessionState.RoundActive, s.State);

            clock.Advance(TimeSpan.FromSeconds(1));
            s.Tick();
            Assert.Equal(SessionState.RoundReview, s.State);
            Assert.Equal(RoundEndReason.TimerExpired, LastRound(s).EndReason);
        }

        [Fact]
        public void AllFinished_EndsRound()
        {
            var (s, _) = NewSession(Base(SessionSettings.SelfPaced), "ann", "bob");
            s.Start();

            s.Submit("ann", Exact);
            Assert.Equal(SessionState.RoundActive, s.State);

            s.Submit("bob", Near);
            Assert.Equal(SessionState.RoundReview, s.State);
            Assert.Equal(RoundEndReason.AllFinished, LastRound(s).EndReason);
        }

        [Fact]
        public void AllFinished_CountsDoneButton()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann", "bob");
            s.Start();

            s.Submit("ann", Exact);
            s.MarkDone("ann");
            s.MarkDone("bob");

            Assert.Equal(RoundEndReason.AllFinished, LastRound(s).EndReason);
        }

        [Fact]
        public void AllFinished_PlayerLeaving_CanEndRound()
        {
            var (s, _) = NewSession(Base(SessionSettings.SelfPaced), "ann", "bob");
            s.Start();

            s.Submit("ann", Exact);
            s.RemovePlayer("bob");

            Assert.Equal(RoundEndReason.AllFinished, LastRound(s).EndReason);
        }

        [Fact]
        public void TargetHit_KeepsRoundOpenForGraceWindow_SoOthersCanTie()
        {
            var (s, clock) = NewSession(Base(SessionSettings.Blitz), "ann", "bob");
            s.Start();
            s.TakeEvents();

            clock.Advance(TimeSpan.FromSeconds(5));
            s.Submit("ann", Exact);
            var hit = s.TakeEvents().OfType<TargetHit>().Single();
            Assert.Equal("ann", hit.PlayerId);
            Assert.Equal(clock.UtcNow + TimeSpan.FromSeconds(3), hit.RoundEndsAt);

            clock.Advance(TimeSpan.FromSeconds(2));
            Assert.Equal(PlayerActionStatus.Accepted, s.Submit("bob", Exact).Status);

            clock.Advance(TimeSpan.FromSeconds(1));
            s.Tick();

            Assert.Equal(RoundEndReason.TargetHit, LastRound(s).EndReason);
            Assert.Equal(RoundScorer.MaxScore, ResultFor(s, "ann").Counted!.Result.Score);
            Assert.Equal(RoundScorer.MaxScore, ResultFor(s, "bob").Counted!.Result.Score);
        }

        [Fact]
        public void TargetHit_WithZeroGraceWindow_EndsImmediately()
        {
            var settings = Base(SessionSettings.Blitz) with { TargetHitGraceWindow = TimeSpan.Zero };
            var (s, _) = NewSession(settings, "ann", "bob");
            s.Start();

            s.Submit("ann", Exact);

            Assert.Equal(SessionState.RoundReview, s.State);
            Assert.Equal(RoundEndReason.TargetHit, LastRound(s).EndReason);
            Assert.Equal(PlayerActionStatus.RoundNotActive, s.Submit("bob", Exact).Status);
        }

        [Fact]
        public void TargetHit_OutsideBlitz_DoesNotEndRound()
        {
            var (s, clock) = NewSession(Base(SessionSettings.Classic), "ann", "bob");
            s.Start();

            s.Submit("ann", Exact);
            clock.Advance(TimeSpan.FromSeconds(10));
            s.Tick();

            Assert.Equal(SessionState.RoundActive, s.State);
        }

        [Fact]
        public void EndRound_ByHost()
        {
            var (s, _) = NewSession(Base(SessionSettings.SelfPaced), "ann");
            s.Start();

            s.EndRound();

            Assert.Equal(RoundEndReason.EndedByHost, LastRound(s).EndReason);
        }

        [Fact]
        public void EndRound_WhenNoRoundActive_Throws()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            Assert.Throws<InvalidOperationException>(s.EndRound);
        }

        // ================================================================
        //  Scoring
        // ================================================================

        [Fact]
        public void SpeedBonus_AwardedForAccurateAnswer()
        {
            var (s, clock) = NewSession(Base(SessionSettings.Blitz), "ann");
            s.Start();
            clock.Advance(TimeSpan.FromSeconds(15)); // 45 of 60 seconds left

            var outcome = s.Submit("ann", Exact);

            Assert.Equal(15, outcome.Submission!.SpeedBonus);   // 20 * 45/60
            Assert.Equal(115, outcome.Submission.Total);
        }

        [Fact]
        public void SpeedBonus_NotAwardedBelowThreshold()
        {
            var (s, _) = NewSession(Base(SessionSettings.Blitz), "ann");
            s.Start();

            var outcome = s.Submit("ann", Near);

            Assert.True(outcome.Submission!.Result.Score < 90);
            Assert.Equal(0, outcome.Submission.SpeedBonus);
        }

        [Fact]
        public void CurrentAvailableSpeedBonus_DrainsOverTheRound()
        {
            var (s, clock) = NewSession(Base(SessionSettings.Blitz), "ann");
            Assert.Equal(0, s.CurrentAvailableSpeedBonus());

            s.Start();
            Assert.Equal(20, s.CurrentAvailableSpeedBonus());

            clock.Advance(TimeSpan.FromSeconds(30));
            Assert.Equal(10, s.CurrentAvailableSpeedBonus());
        }

        [Fact]
        public void NoAnswer_RoundDoesNotCount()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann", "bob");
            s.Start();
            s.Submit("ann", Exact);
            s.EndRound();

            var bob = ResultFor(s, "bob");
            Assert.False(bob.Counts);
            Assert.Null(bob.Counted);

            var standing = s.GetStandings().Single(p => p.PlayerId == "bob");
            Assert.Equal(0, standing.RoundsCounted);
            Assert.Equal(0, standing.TotalPoints);
        }

        [Fact]
        public void Standings_SumTotalsAndAverageCountedRoundsOnly()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann", "bob");
            s.Start();

            // Round 1: both answer.
            s.Submit("ann", Exact);
            s.Submit("bob", Exact);
            s.EndRound();
            s.NextRound();

            // Round 2: only Ann answers; Bob's round doesn't count.
            s.Submit("ann", Far);
            s.EndRound();

            var standings = s.GetStandings();
            var ann = standings.Single(p => p.PlayerId == "ann");
            var bob = standings.Single(p => p.PlayerId == "bob");
            int farScore = RoundScorer.ScoreSubmission(Target, 5);

            Assert.Equal("ann", standings[0].PlayerId);
            Assert.Equal(100 + farScore, ann.TotalPoints);
            Assert.Equal(2, ann.RoundsCounted);
            Assert.Equal((100 + farScore) / 2.0, ann.AverageScore);

            Assert.Equal(100, bob.TotalPoints);
            Assert.Equal(1, bob.RoundsCounted);
            Assert.Equal(100, bob.AverageScore);   // not dragged down by the round he missed
        }

        // ================================================================
        //  Game length and flow
        // ================================================================

        [Fact]
        public void FixedRounds_FinishAfterLastReview()
        {
            var settings = Base(SessionSettings.Classic) with { Length = GameLength.Rounds(2) };
            var (s, _) = NewSession(settings, "ann");
            s.Start();

            s.EndRound();
            Assert.False(s.TakeEvents().OfType<RoundEnded>().Single().IsFinalRound);
            s.NextRound();

            s.EndRound();
            Assert.True(s.TakeEvents().OfType<RoundEnded>().Single().IsFinalRound);
            s.NextRound();

            Assert.Equal(SessionState.Finished, s.State);
            Assert.Single(s.TakeEvents().OfType<GameFinished>());
        }

        [Fact]
        public void TimedGame_StopsStartingRoundsOnceTimeIsUp()
        {
            var settings = Base(SessionSettings.Classic) with { Length = GameLength.Timed(TimeSpan.FromMinutes(2)) };
            var (s, clock) = NewSession(settings, "ann");
            s.Start();

            clock.Advance(TimeSpan.FromSeconds(90));   // round 1 times out at 1:30
            s.Tick();
            s.NextRound();
            Assert.Equal(SessionState.RoundActive, s.State);

            clock.Advance(TimeSpan.FromSeconds(90));   // round 2 times out at 3:00
            s.Tick();
            s.NextRound();
            Assert.Equal(SessionState.Finished, s.State);
            Assert.Equal(2, s.CompletedRounds.Count);
        }

        [Fact]
        public void OpenEnded_RunsUntilHostEndsGame()
        {
            var settings = Base(SessionSettings.Classic) with { Length = GameLength.OpenEnded };
            var (s, _) = NewSession(settings, "ann");
            s.Start();

            for (int i = 0; i < 5; i++)
            {
                s.EndRound();
                s.NextRound();
            }

            Assert.Equal(SessionState.RoundActive, s.State);
            s.EndGame();
            Assert.Equal(SessionState.Finished, s.State);
        }

        [Fact]
        public void AutoAdvance_StartsNextRoundAfterReview()
        {
            var settings = Base(SessionSettings.Classic) with { AutoAdvanceAfter = TimeSpan.FromSeconds(10) };
            var (s, clock) = NewSession(settings, "ann");
            s.Start();
            s.EndRound();

            clock.Advance(TimeSpan.FromSeconds(10));
            s.Tick();

            Assert.Equal(SessionState.RoundActive, s.State);
            Assert.Equal(2, s.RoundNumber);
        }

        [Fact]
        public void NextRound_OutsideReview_Throws()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            s.Start();
            Assert.Throws<InvalidOperationException>(s.NextRound);
        }

        [Fact]
        public void EndGame_MidRound_KeepsThatRoundsResults()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            s.Start();
            s.Submit("ann", Exact);

            s.EndGame();

            Assert.Equal(SessionState.Finished, s.State);
            Assert.Equal(100, s.GetStandings().Single().TotalPoints);
            Assert.Throws<InvalidOperationException>(s.EndGame);
            Assert.Throws<InvalidOperationException>(() => s.AddPlayer("bob", "Bob"));
        }

        // ================================================================
        //  Players
        // ================================================================

        [Fact]
        public void AddPlayer_DuplicateId_Throws()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            Assert.Throws<ArgumentException>(() => s.AddPlayer("ann", "Another Ann"));
        }

        [Fact]
        public void Rejoin_KeepsPastResults()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann", "bob");
            s.Start();
            s.Submit("ann", Exact);
            s.EndRound();

            Assert.True(s.RemovePlayer("ann"));
            Assert.True(s.GetStandings().Single(p => p.PlayerId == "ann").HasLeft);

            s.AddPlayer("ann", "Ann");

            var ann = s.GetStandings().Single(p => p.PlayerId == "ann");
            Assert.False(ann.HasLeft);
            Assert.Equal(100, ann.TotalPoints);
            Assert.Equal(2, s.Players.Count);
        }

        [Fact]
        public void RemovePlayer_Unknown_ReturnsFalse()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            Assert.False(s.RemovePlayer("zed"));
        }

        [Fact]
        public void EverybodyLeaving_FinishesGameAtNextAdvance()
        {
            var (s, _) = NewSession(Base(SessionSettings.Classic), "ann");
            s.Start();
            s.EndRound();
            s.RemovePlayer("ann");

            s.NextRound();

            Assert.Equal(SessionState.Finished, s.State);
        }
    }
}
