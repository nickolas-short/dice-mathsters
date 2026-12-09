using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using DiceMathsters.Domain.Game;

namespace DiceMathsters.Domain.Session
{
    /// <summary>Where a <see cref="GameSession"/> is in its lifecycle.</summary>
    public enum SessionState
    {
        /// <summary>Players are joining; no round has started.</summary>
        Lobby,

        /// <summary>A round is in progress and accepting submissions.</summary>
        RoundActive,

        /// <summary>A round has ended and its results are being shown.</summary>
        RoundReview,

        /// <summary>The game is over.</summary>
        Finished
    }

    /// <summary>Why a round ended.</summary>
    public enum RoundEndReason
    {
        /// <summary>The round timer ran out.</summary>
        TimerExpired,

        /// <summary>Every player in the round finished.</summary>
        AllFinished,

        /// <summary>Someone hit the target exactly and the grace window closed.</summary>
        TargetHit,

        /// <summary>The host (teacher or game host) ended the round.</summary>
        EndedByHost
    }

    /// <summary>The result of a player's action (submit or "I'm done").</summary>
    public enum PlayerActionStatus
    {
        /// <summary>The action was accepted. A submission may still be invalid and score 0.</summary>
        Accepted,

        /// <summary>No round is accepting submissions right now.</summary>
        RoundNotActive,

        /// <summary>The player is not in this session.</summary>
        UnknownPlayer,

        /// <summary>The player joined after this round started and will play from the next one.</summary>
        NotInRound,

        /// <summary>The player has already locked in their answer for this round.</summary>
        AlreadyFinished,

        /// <summary>The session's settings do not allow this action.</summary>
        NotAllowed
    }

    /// <summary>A player in a session.</summary>
    public sealed class Player
    {
        /// <summary>A stable identifier chosen by the host or transport layer.</summary>
        public string Id { get; }

        /// <summary>The display name.</summary>
        public string Name { get; internal set; }

        /// <summary>True when the player has left. Their past results are kept,
        /// and they can rejoin with the same <see cref="Id"/>.</summary>
        public bool HasLeft { get; internal set; }

        internal Player(string id, string name)
        {
            Id   = id;
            Name = name;
        }
    }

    /// <summary>One scored submission made during a round.</summary>
    /// <param name="Result">The evaluated and scored expression.</param>
    /// <param name="Elapsed">How long after the round started it was made.</param>
    /// <param name="SpeedBonus">The speed bonus it earned (0 if none).</param>
    public sealed record ScoredSubmission(SubmissionResult Result, TimeSpan Elapsed, int SpeedBonus)
    {
        /// <summary>Round score plus speed bonus.</summary>
        public int Total => Result.Score + SpeedBonus;
    }

    /// <summary>The outcome of <see cref="GameSession.Submit"/>.</summary>
    /// <param name="Status">Whether the submission was accepted.</param>
    /// <param name="Submission">The scored submission when accepted; otherwise <c>null</c>.</param>
    public sealed record SubmitOutcome(PlayerActionStatus Status, ScoredSubmission? Submission);

    /// <summary>One player's result for a finished round.</summary>
    /// <param name="PlayerId">The player.</param>
    /// <param name="Counted">The submission that counts for this round, or <c>null</c>
    /// if the player never submitted, in which case the round does not count for them.</param>
    /// <param name="SubmissionCount">How many submissions the player made.</param>
    public sealed record RoundPlayerResult(string PlayerId, ScoredSubmission? Counted, int SubmissionCount)
    {
        /// <summary>False when the player gave no answer: the round is left out
        /// of their total and averages.</summary>
        public bool Counts => Counted != null;

        /// <summary>Points this round adds to the player's total.</summary>
        public int Total => Counted?.Total ?? 0;
    }

    /// <summary>The results of one finished round.</summary>
    public sealed record RoundResult(
        int RoundNumber,
        RoundSetup Setup,
        RoundEndReason EndReason,
        IReadOnlyList<RoundPlayerResult> Players);

    /// <summary>A player's standing across the game so far.</summary>
    /// <param name="PlayerId">The player.</param>
    /// <param name="Name">The player's display name.</param>
    /// <param name="TotalPoints">Sum of counted round totals (scores plus speed bonuses).</param>
    /// <param name="RoundsCounted">Rounds in which the player gave an answer.</param>
    /// <param name="AverageScore">Mean round score (without bonuses) over counted rounds; 0 if none.</param>
    /// <param name="HasLeft">Whether the player has left the session.</param>
    public sealed record PlayerStanding(
        string PlayerId,
        string Name,
        int TotalPoints,
        int RoundsCounted,
        double AverageScore,
        bool HasLeft);

    // --------------------------------------------------------------------
    //  Events
    // --------------------------------------------------------------------

    /// <summary>
    /// Something that happened in a session. A transport layer collects these
    /// with <see cref="GameSession.TakeEvents"/> and decides who should see each.
    /// </summary>
    /// <remarks>
    /// Serializable with <see cref="SessionJson"/>. Each event carries a
    /// <c>"type"</c> discriminator, so serialize it as <see cref="SessionEvent"/>
    /// (not as its concrete type) to keep the discriminator in the JSON.
    /// </remarks>
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
    [JsonDerivedType(typeof(PlayerJoined),    "playerJoined")]
    [JsonDerivedType(typeof(PlayerLeft),      "playerLeft")]
    [JsonDerivedType(typeof(RoundStarted),    "roundStarted")]
    [JsonDerivedType(typeof(PlayerSubmitted), "playerSubmitted")]
    [JsonDerivedType(typeof(PlayerFinished),  "playerFinished")]
    [JsonDerivedType(typeof(SubmissionReceived), "submissionReceived")]
    [JsonDerivedType(typeof(TargetHit),       "targetHit")]
    [JsonDerivedType(typeof(RoundEnded),      "roundEnded")]
    [JsonDerivedType(typeof(GameFinished),    "gameFinished")]
    public abstract record SessionEvent
    {
        // Internal so only the engine (Domain) can define event types;
        // other projects can still read and pattern-match every event.
        internal SessionEvent() { }
    }

    /// <summary>A player joined (or rejoined) the session.</summary>
    public sealed record PlayerJoined(string PlayerId, string Name) : SessionEvent;

    /// <summary>A player left the session.</summary>
    public sealed record PlayerLeft(string PlayerId) : SessionEvent;

    /// <summary>A round started.</summary>
    /// <param name="RoundNumber">1-based round number.</param>
    /// <param name="Setup">Dice, target and rules for the round.</param>
    /// <param name="StartedAt">When the round started.</param>
    /// <param name="EndsAt">When the timer runs out, or <c>null</c> for an untimed round.</param>
    public sealed record RoundStarted(int RoundNumber, RoundSetup Setup, DateTimeOffset StartedAt, DateTimeOffset? EndsAt) : SessionEvent;

    /// <summary>A player made a submission.</summary>
    public sealed record PlayerSubmitted(string PlayerId, ScoredSubmission Submission) : SessionEvent;

    /// <summary>
    /// The public form of <see cref="PlayerSubmitted"/>: a player made a
    /// submission, without revealing what it was. The engine never raises
    /// this; event visibility rules send it to other players in place of
    /// <see cref="PlayerSubmitted"/> so they cannot copy the answer.
    /// </summary>
    public sealed record SubmissionReceived(string PlayerId) : SessionEvent;

    /// <summary>A player locked in their answer for the round.</summary>
    public sealed record PlayerFinished(string PlayerId) : SessionEvent;

    /// <summary>Someone hit the target exactly; the round now ends at <paramref name="RoundEndsAt"/>.</summary>
    public sealed record TargetHit(string PlayerId, DateTimeOffset RoundEndsAt) : SessionEvent;

    /// <summary>A round ended.</summary>
    /// <param name="Result">The round's results.</param>
    /// <param name="IsFinalRound">True when the game finishes after this round's review.</param>
    /// <param name="ReviewEndsAt">When the game auto-advances, or <c>null</c> if the host advances.</param>
    public sealed record RoundEnded(RoundResult Result, bool IsFinalRound, DateTimeOffset? ReviewEndsAt) : SessionEvent;

    /// <summary>The game finished.</summary>
    public sealed record GameFinished(IReadOnlyList<PlayerStanding> Standings) : SessionEvent;
}
