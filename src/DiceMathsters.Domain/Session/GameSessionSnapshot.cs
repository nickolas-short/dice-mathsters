using System;
using System.Collections.Generic;
using DiceMathsters.Domain.Game;

namespace DiceMathsters.Domain.Session
{
    /// <summary>
    /// Everything needed to rebuild a <see cref="GameSession"/>: settings,
    /// players, finished rounds, the round in progress (with every submission)
    /// and any events not yet collected.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Take one with <see cref="GameSession.ToSnapshot"/>, store or send it
    /// (as JSON with <see cref="SessionJson"/>), and rebuild the session with
    /// <see cref="GameSession.Restore"/>. Timers are stored as absolute times,
    /// so a round that should have ended while the session was stored ends on
    /// the first command or <see cref="GameSession.Tick"/> after restoring.
    /// </para>
    /// <para>
    /// The random generator's internal state is not part of the snapshot:
    /// rounds started after a restore use whatever <see cref="Random.IRandomProvider"/>
    /// the session is restored with.
    /// </para>
    /// </remarks>
    /// <param name="Version">The snapshot format version; see <see cref="CurrentVersion"/>.</param>
    /// <param name="Settings">The rules the session runs with.</param>
    /// <param name="State">Where the session is in its lifecycle.</param>
    /// <param name="Players">Everyone who has joined, in join order, including players who left.</param>
    /// <param name="CompletedRounds">Results of every finished round, in order.</param>
    /// <param name="RoundNumber">The current (or most recent) round number; 0 before the game starts.</param>
    /// <param name="ActiveRound">The round in progress; set only in <see cref="SessionState.RoundActive"/>.</param>
    /// <param name="GameStartedAt">When the game started, or <c>null</c> while in the lobby.</param>
    /// <param name="ReviewEndsAt">When the review auto-advances, or <c>null</c>.</param>
    /// <param name="FinishAfterReview">True when the game finishes after the current review.</param>
    /// <param name="PendingEvents">Events raised but not yet collected with <see cref="GameSession.TakeEvents"/>.</param>
    public sealed record GameSessionSnapshot(
        int Version,
        SessionSettings Settings,
        SessionState State,
        IReadOnlyList<PlayerSnapshot> Players,
        IReadOnlyList<RoundResult> CompletedRounds,
        int RoundNumber,
        ActiveRoundSnapshot? ActiveRound,
        DateTimeOffset? GameStartedAt,
        DateTimeOffset? ReviewEndsAt,
        bool FinishAfterReview,
        IReadOnlyList<SessionEvent> PendingEvents)
    {
        /// <summary>
        /// The format version written by this build. Bump it when the snapshot
        /// shape changes in a way older snapshots cannot be read with.
        /// </summary>
        public const int CurrentVersion = 1;
    }

    /// <summary>A player as stored in a <see cref="GameSessionSnapshot"/>.</summary>
    public sealed record PlayerSnapshot(string Id, string Name, bool HasLeft);

    /// <summary>The round in progress, as stored in a <see cref="GameSessionSnapshot"/>.</summary>
    /// <param name="Setup">The round's dice, target and rules.</param>
    /// <param name="StartedAt">When the round started.</param>
    /// <param name="TimerEndsAt">When the round timer runs out, or <c>null</c> for an untimed round.</param>
    /// <param name="GraceEndsAt">When the target-hit grace window closes, or <c>null</c> if nobody has hit it yet.</param>
    /// <param name="Participants">The players taking part in this round, with their submissions.</param>
    public sealed record ActiveRoundSnapshot(
        RoundSetup Setup,
        DateTimeOffset StartedAt,
        DateTimeOffset? TimerEndsAt,
        DateTimeOffset? GraceEndsAt,
        IReadOnlyList<ParticipantSnapshot> Participants);

    /// <summary>One player's progress in the round in progress.</summary>
    /// <param name="PlayerId">The player.</param>
    /// <param name="Submissions">Every submission they made this round, oldest first.</param>
    /// <param name="Finished">True once they have locked in their answer.</param>
    public sealed record ParticipantSnapshot(string PlayerId, IReadOnlyList<ScoredSubmission> Submissions, bool Finished);
}
