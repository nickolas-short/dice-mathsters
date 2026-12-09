using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiceMathsters.Domain.Dice;
using DiceMathsters.Domain.Game;
using DiceMathsters.Domain.Random;
using DiceMathsters.Domain.Session;
using DiceMathsters.Domain.Time;
using Xunit;

namespace DiceMathsters.Domain.Tests.Session
{
    public class SessionSerializationTests
    {
        // Same fixture as GameSessionTests: every round rolls 2,3,4,5,6,10 and targets 9.
        // Each round consumes exactly 7 values, so a fresh provider lines up with a used one.
        private const string Exact = "4+5";   // 9  -> 100
        private const string Near  = "4+6";   // 10 -> 83

        private static FixedRandomProvider Dice() => new(2, 3, 4, 5, 6, 10, 9);

        private static SessionSettings Blitz() =>
            SessionSettings.Blitz with { DiceRules = ValidationRules.SubsetAllowed, Length = GameLength.Rounds(3) };

        private static (GameSession Session, ManualClock Clock) NewSession(SessionSettings settings, params string[] players)
        {
            var clock   = new ManualClock();
            var session = new GameSession(settings, Dice(), clock);
            foreach (var id in players)
                session.AddPlayer(id, id.ToUpperInvariant());
            return (session, clock);
        }

        private static GameSession RoundTrip(GameSession session, IClock clock)
            => GameSession.Restore(SessionJson.DeserializeSnapshot(SessionJson.Serialize(session.ToSnapshot())), Dice(), clock);

        private static string Json(GameSession s) => SessionJson.Serialize(s.ToSnapshot());

        /// <summary>A Blitz game mid-round with a bit of everything: submissions,
        /// a target hit inside the grace window, a player who left, a late joiner,
        /// one finished round and events not yet collected.</summary>
        private static (GameSession Session, ManualClock Clock) BusySession()
        {
            var (s, clock) = NewSession(Blitz() with { AutoAdvanceAfter = TimeSpan.FromSeconds(5) }, "ann", "bob", "cat");
            s.Start();
            s.Submit("ann", Near);
            clock.Advance(TimeSpan.FromSeconds(61));
            s.Tick();                          // round 1 ends on the timer
            clock.Advance(TimeSpan.FromSeconds(5));
            s.Tick();                          // auto-advance into round 2
            s.TakeEvents();

            clock.Advance(TimeSpan.FromSeconds(10));
            s.Submit("ann", Near);
            s.Submit("bob", "2+");             // invalid, scores 0
            s.Submit("bob", Exact);            // opens the grace window
            s.RemovePlayer("cat");
            s.AddPlayer("dan", "DAN");         // plays from round 3
            return (s, clock);
        }

        // ================================================================
        //  Snapshots
        // ================================================================

        [Fact]
        public void Snapshot_RoundTripsThroughJson_Exactly()
        {
            var (s, clock) = BusySession();
            var json = Json(s);

            var restored = RoundTrip(s, clock);

            Assert.Equal(json, Json(restored));
        }

        [Fact]
        public void Restored_Session_ExposesSameState()
        {
            var (s, clock) = BusySession();

            var r = RoundTrip(s, clock);

            Assert.Equal(SessionState.RoundActive, r.State);
            Assert.Equal(2, r.RoundNumber);
            Assert.Equal(s.RoundEndsAt, r.RoundEndsAt);
            Assert.Equal(s.CurrentRound!.Target, r.CurrentRound!.Target);
            Assert.Equal(s.CurrentRound.Dice.Values, r.CurrentRound.Dice.Values);
            Assert.Equal(s.Players.Select(p => (p.Id, p.Name, p.HasLeft)), r.Players.Select(p => (p.Id, p.Name, p.HasLeft)));
            Assert.Equal(s.CurrentAvailableSpeedBonus(), r.CurrentAvailableSpeedBonus());
            Assert.Equal(
                SessionJson.Serialize(s.TakeEvents()),
                SessionJson.Serialize(r.TakeEvents()));
        }

        [Fact]
        public void Restored_Session_PlaysOnExactlyLikeTheOriginal()
        {
            var (original, clock) = BusySession();
            var restored = RoundTrip(original, clock);

            foreach (var s in new[] { original, restored })
            {
                s.Submit("ann", Exact);        // ties inside the grace window
                s.Submit("dan", Exact);        // late joiner: not in this round
            }
            clock.Advance(TimeSpan.FromSeconds(3));
            foreach (var s in new[] { original, restored })
            {
                s.Tick();                      // grace window closes
                s.NextRound();
                s.Submit("dan", Exact);
                s.EndGame();
            }

            Assert.Equal(SessionState.Finished, restored.State);
            Assert.Equal(Json(original), Json(restored));
            Assert.Equal(RoundEndReason.TargetHit, restored.CompletedRounds[1].EndReason);
            Assert.Equal(
                original.GetStandings().Select(p => (p.PlayerId, p.TotalPoints)),
                restored.GetStandings().Select(p => (p.PlayerId, p.TotalPoints)));
        }

        [Fact]
        public void Restore_TimerThatExpiredWhileStored_FiresOnNextTick()
        {
            var (s, clock) = NewSession(Blitz(), "ann");
            s.Start();
            s.Submit("ann", Near);
            var json = Json(s);

            clock.Advance(TimeSpan.FromMinutes(10));   // the session sat in storage
            var r = GameSession.Restore(SessionJson.DeserializeSnapshot(json), Dice(), clock);
            Assert.Equal(SessionState.RoundActive, r.State);

            r.Tick();

            Assert.Equal(SessionState.RoundReview, r.State);
            Assert.Equal(RoundEndReason.TimerExpired, r.CompletedRounds[0].EndReason);
            Assert.Equal(1, r.CompletedRounds[0].Players.Single().SubmissionCount);
        }

        [Fact]
        public void Restore_Lobby_CanStart()
        {
            var (s, clock) = NewSession(Blitz(), "ann");
            var r = RoundTrip(s, clock);

            r.Start();

            Assert.Equal(SessionState.RoundActive, r.State);
            Assert.Equal(9, r.CurrentRound!.Target);
        }

        [Fact]
        public void Restore_Review_KeepsFinalRoundFlag()
        {
            var (s, clock) = NewSession(Blitz() with { Length = GameLength.Rounds(1) }, "ann");
            s.Start();
            s.EndRound();

            var r = RoundTrip(s, clock);
            r.NextRound();

            Assert.Equal(SessionState.Finished, r.State);
        }

        [Fact]
        public void Restore_FinishedGame_KeepsStandings()
        {
            var (s, clock) = NewSession(Blitz(), "ann", "bob");
            s.Start();
            s.Submit("ann", Exact);
            s.EndGame();

            var r = RoundTrip(s, clock);

            Assert.Equal(SessionState.Finished, r.State);
            Assert.Equal("ann", r.GetStandings()[0].PlayerId);
            Assert.Equal(s.GetStandings()[0].TotalPoints, r.GetStandings()[0].TotalPoints);
        }

        [Fact]
        public void Restore_TimedGame_KeepsStartTime()
        {
            var settings = Blitz() with { Length = GameLength.Timed(TimeSpan.FromMinutes(2)), EndOnTargetHit = false };
            var (s, clock) = NewSession(settings, "ann");
            s.Start();
            clock.Advance(TimeSpan.FromSeconds(61));
            s.Tick();
            s.NextRound();                             // round 2 starts at 1:01

            var r = RoundTrip(s, clock);
            clock.Advance(TimeSpan.FromSeconds(61));   // 2:02: game time is up
            r.Tick();
            r.NextRound();

            Assert.Equal(SessionState.Finished, r.State);
            Assert.Equal(2, r.CompletedRounds.Count);
        }

        [Fact]
        public void Snapshot_DoesNotChangeTheSession()
        {
            var (s, clock) = NewSession(Blitz(), "ann");
            s.Start();
            clock.Advance(TimeSpan.FromMinutes(5));    // the timer is due but not yet applied

            var snapshot = s.ToSnapshot();

            Assert.Equal(SessionState.RoundActive, snapshot.State);
            Assert.Equal(SessionState.RoundActive, s.State);
            Assert.NotEmpty(s.TakeEvents());           // pending events were not cleared
        }

        [Fact]
        public void Snapshot_IsIndependentOfLaterChanges()
        {
            var (s, _) = NewSession(Blitz(), "ann", "bob");
            s.Start();
            var snapshot = s.ToSnapshot();

            s.Submit("ann", Near);
            s.TakeEvents();

            Assert.Empty(snapshot.ActiveRound!.Participants.Single(p => p.PlayerId == "ann").Submissions);
            Assert.NotEmpty(snapshot.PendingEvents);
        }

        // ================================================================
        //  Invalid snapshots
        // ================================================================

        private static GameSessionSnapshot Started()
        {
            var (s, _) = NewSession(Blitz(), "ann");
            s.Start();
            return s.ToSnapshot();
        }

        private static void AssertRejected(GameSessionSnapshot snapshot)
            => Assert.Throws<ArgumentException>(() => GameSession.Restore(snapshot, Dice(), new ManualClock()));

        [Fact]
        public void Restore_UnknownVersion_IsRejected()
            => AssertRejected(Started() with { Version = GameSessionSnapshot.CurrentVersion + 1 });

        [Fact]
        public void Restore_ActiveRoundOutsideRoundActive_IsRejected()
            => AssertRejected(Started() with { State = SessionState.RoundReview });

        [Fact]
        public void Restore_RoundActiveWithoutRound_IsRejected()
            => AssertRejected(Started() with { ActiveRound = null });

        [Fact]
        public void Restore_ParticipantWhoIsNotAPlayer_IsRejected()
        {
            var s = Started();
            AssertRejected(s with { Players = Array.Empty<PlayerSnapshot>() });
        }

        [Fact]
        public void Restore_DuplicatePlayers_IsRejected()
        {
            var s = Started();
            AssertRejected(s with { Players = new[] { s.Players[0], s.Players[0] } });
        }

        [Fact]
        public void Restore_LobbyWithRounds_IsRejected()
        {
            var s = Started();
            AssertRejected(s with { State = SessionState.Lobby, ActiveRound = null });
        }

        [Fact]
        public void Restore_InvalidSettings_IsRejected()
            => AssertRejected(Started() with { Settings = Blitz() with { RoundDuration = null } });

        [Fact]
        public void Deserialize_DieShowingImpossibleValue_IsRejected()
        {
            var node = JsonNode.Parse(Json(NewStarted()))!;
            node["activeRound"]!["setup"]!["dice"]!["rolls"]![0]!["value"] = 9;   // on a d4

            var ex = Assert.Throws<JsonException>(() => SessionJson.DeserializeSnapshot(node.ToJsonString()));
            Assert.Contains("out of range", ex.Message);
        }

        [Fact]
        public void Deserialize_MissingRequiredValue_IsRejected()
        {
            var node = JsonNode.Parse(Json(NewStarted()))!.AsObject();
            node.Remove("players");

            Assert.Throws<JsonException>(() => SessionJson.DeserializeSnapshot(node.ToJsonString()));
        }

        [Fact]
        public void Deserialize_NullJson_IsRejected()
            => Assert.Throws<JsonException>(() => SessionJson.DeserializeSnapshot("null"));

        [Fact]
        public void Deserialize_Malformed_IsRejected()
            => Assert.ThrowsAny<JsonException>(() => SessionJson.DeserializeSnapshot("{ not json"));

        private static GameSession NewStarted()
        {
            var (s, _) = NewSession(Blitz(), "ann");
            s.Start();
            return s;
        }

        // ================================================================
        //  Events
        // ================================================================

        /// <summary>Plays a game that raises every kind of event.</summary>
        private static IReadOnlyList<SessionEvent> AllEventKinds()
        {
            var (s, clock) = NewSession(Blitz(), "ann", "bob");
            s.RemovePlayer("bob");
            s.Start();
            s.Submit("ann", Exact);
            clock.Advance(TimeSpan.FromSeconds(3));
            s.Tick();
            s.EndGame();

            var settings = SessionSettings.Classic with { DiceRules = ValidationRules.SubsetAllowed };
            var (c, _) = NewSession(settings, "cat");
            c.Start();
            c.MarkDone("cat");

            return s.TakeEvents().Concat(c.TakeEvents()).ToList();
        }

        [Fact]
        public void Events_CoverEveryKind()
        {
            var kinds = AllEventKinds().Select(e => e.GetType()).Distinct().ToList();
            var all = typeof(SessionEvent).Assembly.GetTypes()
                .Where(t => t.IsSubclassOf(typeof(SessionEvent)) && !t.IsAbstract)
                .Where(t => t != typeof(SubmissionReceived));   // made by visibility rules, not the engine

            Assert.All(all, t => Assert.Contains(t, kinds));
        }

        [Fact]
        public void Events_RoundTripThroughJson()
        {
            var events = AllEventKinds();
            var json = SessionJson.Serialize(events);

            var back = SessionJson.DeserializeEvents(json);
            Assert.Equal(new SubmissionReceived("ann"), SessionJson.DeserializeEvent(SessionJson.Serialize(new SubmissionReceived("ann"))));

            Assert.Equal(events.Select(e => e.GetType()), back.Select(e => e.GetType()));
            Assert.Equal(json, SessionJson.Serialize(back));
        }

        [Fact]
        public void Event_SingleRoundTrip_KeepsData()
        {
            var submitted = AllEventKinds().OfType<PlayerSubmitted>().First();

            var back = Assert.IsType<PlayerSubmitted>(SessionJson.DeserializeEvent(SessionJson.Serialize(submitted)));

            Assert.Equal("ann", back.PlayerId);
            Assert.Equal(submitted.Submission.Result.Expression, back.Submission.Result.Expression);
            Assert.Equal(submitted.Submission.Result.Value, back.Submission.Result.Value);
            Assert.Equal(submitted.Submission.Total, back.Submission.Total);
            Assert.Equal(submitted.Submission.Elapsed, back.Submission.Elapsed);
        }

        [Fact]
        public void Event_Json_HasTypeDiscriminatorAndReadableEnums()
        {
            var ended = AllEventKinds().OfType<RoundEnded>().First();

            var node = JsonNode.Parse(SessionJson.Serialize(ended))!;

            Assert.Equal("roundEnded", (string?)node["type"]);
            Assert.Equal("targetHit", (string?)node["result"]!["endReason"]);
            Assert.Equal("d20", (string?)node["result"]!["setup"]!["dice"]!["rolls"]![5]!["diceType"]);
        }

        [Fact]
        public void Event_DiscriminatorNotFirst_IsAccepted()
        {
            var e = SessionJson.DeserializeEvent("""{ "playerId": "ann", "type": "playerLeft" }""");

            Assert.Equal(new PlayerLeft("ann"), e);
        }

        [Fact]
        public void Event_UnknownType_IsRejected()
            => Assert.ThrowsAny<JsonException>(() => SessionJson.DeserializeEvent("""{ "type": "nope" }"""));

        [Fact]
        public void InvalidSubmission_RoundTripsWithItsFailure()
        {
            var (s, _) = NewSession(Blitz(), "ann");
            s.Start();
            s.Submit("ann", "4 +");
            var submitted = s.TakeEvents().OfType<PlayerSubmitted>().Single();

            var back = (PlayerSubmitted)SessionJson.DeserializeEvent(SessionJson.Serialize(submitted));

            Assert.False(back.Submission.Result.IsValid);
            Assert.Equal(SubmissionFailure.Syntax, back.Submission.Result.Failure);
            Assert.Equal(submitted.Submission.Result.FailureReason, back.Submission.Result.FailureReason);
            Assert.Null(back.Submission.Result.Value);
        }

        // ================================================================
        //  Domain value guards used by deserialization
        // ================================================================

        [Fact]
        public void DiceRoll_FromValue_StillValidates()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => DiceRoll.FromValue(DiceType.D6, 7));
            Assert.Throws<ArgumentOutOfRangeException>(() => DiceRoll.FromValue((DiceType)7, 1));
        }

        [Fact]
        public void GameLength_RoundTripsEveryKind()
        {
            foreach (var length in new[] { GameLength.Rounds(4), GameLength.Timed(TimeSpan.FromMinutes(15)), GameLength.OpenEnded })
            {
                var back = JsonSerializer.Deserialize<GameLength>(JsonSerializer.Serialize(length, SessionJson.Options), SessionJson.Options)!;
                Assert.Equal(length.RoundCount, back.RoundCount);
                Assert.Equal(length.Duration, back.Duration);
                Assert.Equal(length.IsOpenEnded, back.IsOpenEnded);
            }
        }

        [Fact]
        public void Settings_RoundTripEveryPreset()
        {
            foreach (var preset in new[] { SessionSettings.Blitz, SessionSettings.SelfPaced, SessionSettings.Classic })
            {
                var json = JsonSerializer.Serialize(preset, SessionJson.Options);
                var back = JsonSerializer.Deserialize<SessionSettings>(json, SessionJson.Options)!;
                back.Validate();
                Assert.Equal(json, JsonSerializer.Serialize(back, SessionJson.Options));
            }
        }
    }
}
