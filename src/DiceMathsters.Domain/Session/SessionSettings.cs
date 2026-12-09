using System;
using System.Text.Json.Serialization;
using DiceMathsters.Domain.Game;

namespace DiceMathsters.Domain.Session
{
    /// <summary>How many submissions a player may make per round, and which one counts.</summary>
    public enum SubmissionPolicy
    {
        /// <summary>One submission, locked in as soon as it is made.</summary>
        Single,

        /// <summary>Unlimited submissions; the highest total (score + speed bonus) counts.</summary>
        BestCounts,

        /// <summary>Unlimited submissions; each replaces the previous one.</summary>
        LastCounts
    }

    /// <summary>How long a game lasts.</summary>
    public sealed class GameLength
    {
        /// <summary>Number of rounds, when the game has a fixed round count.</summary>
        public int? RoundCount { get; }

        /// <summary>Total play time, when the game is time-limited. The round in
        /// progress when time runs out is played to its end.</summary>
        public TimeSpan? Duration { get; }

        /// <summary>True when the game continues until the host ends it.</summary>
        public bool IsOpenEnded => RoundCount == null && Duration == null;

        [JsonConstructor]
        private GameLength(int? roundCount, TimeSpan? duration)
        {
            if (roundCount is < 1)
                throw new ArgumentOutOfRangeException(nameof(roundCount), "A game needs at least one round.");
            if (duration is { } d && d <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(duration), "Duration must be positive.");
            if (roundCount != null && duration != null)
                throw new ArgumentException("A game is limited by rounds or by time, not both.");

            RoundCount = roundCount;
            Duration   = duration;
        }

        /// <summary>A game of exactly <paramref name="count"/> rounds.</summary>
        public static GameLength Rounds(int count)
        {
            if (count < 1)
                throw new ArgumentOutOfRangeException(nameof(count), "A game needs at least one round.");
            return new GameLength(count, null);
        }

        /// <summary>A game that stops starting new rounds once <paramref name="duration"/> has passed.</summary>
        public static GameLength Timed(TimeSpan duration)
        {
            if (duration <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(duration), "Duration must be positive.");
            return new GameLength(null, duration);
        }

        /// <summary>A game that runs until the host ends it.</summary>
        public static readonly GameLength OpenEnded = new(null, null);
    }

    /// <summary>
    /// Accuracy-gated speed bonus. Only a submission whose round score is at
    /// least <see cref="ScoreThreshold"/> earns a bonus (a "cliff"); the bonus
    /// shrinks linearly from <see cref="MaxBonus"/> to 0 over the round's duration.
    /// </summary>
    public sealed class SpeedBonusSettings
    {
        /// <summary>Minimum round score (1–100) needed to earn any bonus.</summary>
        public int ScoreThreshold { get; }

        /// <summary>Bonus awarded for a qualifying submission at the very start of the round.</summary>
        public int MaxBonus { get; }

        /// <summary>Creates speed bonus settings.</summary>
        public SpeedBonusSettings(int scoreThreshold, int maxBonus)
        {
            if (scoreThreshold < RoundScorer.MinScore || scoreThreshold > RoundScorer.MaxScore)
                throw new ArgumentOutOfRangeException(nameof(scoreThreshold),
                    $"Must be between {RoundScorer.MinScore} and {RoundScorer.MaxScore}.");
            if (maxBonus < 1)
                throw new ArgumentOutOfRangeException(nameof(maxBonus), "Must be at least 1.");

            ScoreThreshold = scoreThreshold;
            MaxBonus       = maxBonus;
        }

        /// <summary>
        /// The bonus for a submission with <paramref name="score"/> made with
        /// <paramref name="remaining"/> of <paramref name="roundDuration"/> left.
        /// </summary>
        public int BonusFor(int score, TimeSpan remaining, TimeSpan roundDuration)
            => score >= ScoreThreshold ? AvailableBonus(remaining, roundDuration) : 0;

        /// <summary>
        /// The bonus a qualifying submission would earn with <paramref name="remaining"/>
        /// time left. Clients can use this to draw a draining bonus indicator.
        /// </summary>
        public int AvailableBonus(TimeSpan remaining, TimeSpan roundDuration)
        {
            if (roundDuration <= TimeSpan.Zero) return 0;

            double fraction = Math.Clamp(remaining / roundDuration, 0.0, 1.0);
            return (int)Math.Round(MaxBonus * fraction);
        }
    }

    /// <summary>
    /// Every rule a game session can be configured with. Game modes are named
    /// presets (<see cref="Blitz"/>, <see cref="SelfPaced"/>, <see cref="Classic"/>);
    /// adjust one with a <c>with</c> expression. Settings are checked by
    /// <see cref="Validate"/> when a <see cref="GameSession"/> is created.
    /// </summary>
    /// <remarks>
    /// Preset numbers (round lengths, bonus values, grace windows) are
    /// placeholders until playtesting settles them.
    /// </remarks>
    public sealed record SessionSettings
    {
        // ---- Round content ----

        /// <summary>Controls the target number range.</summary>
        public DifficultyProfile Difficulty { get; init; } = DifficultyProfile.Standard;

        /// <summary>How the rolled dice must be used.</summary>
        public ValidationRules DiceRules { get; init; } = ValidationRules.Strict;

        /// <summary>Which operators players may use.</summary>
        public AllowedOperations Operations { get; init; } = AllowedOperations.Standard;

        // ---- Submissions ----

        /// <summary>How many submissions a player may make per round.</summary>
        public SubmissionPolicy Submissions { get; init; } = SubmissionPolicy.BestCounts;

        /// <summary>Whether players can press "I'm done" to lock in their answer
        /// early. Not meaningful with <see cref="SubmissionPolicy.Single"/>.</summary>
        public bool AllowDoneButton { get; init; }

        // ---- Round end conditions (the host can always end a round) ----

        /// <summary>The round countdown, or <c>null</c> for an untimed round.</summary>
        public TimeSpan? RoundDuration { get; init; } = TimeSpan.FromSeconds(90);

        /// <summary>End the round once every player in it has finished
        /// (submitted under <see cref="SubmissionPolicy.Single"/>, or pressed "I'm done").</summary>
        public bool EndWhenAllFinished { get; init; }

        /// <summary>End the round when someone hits the target exactly (Blitz).</summary>
        public bool EndOnTargetHit { get; init; }

        /// <summary>After the first exact hit, how long the round stays open so
        /// near-simultaneous exact answers can tie. Zero means first wins.</summary>
        public TimeSpan TargetHitGraceWindow { get; init; } = TimeSpan.FromSeconds(3);

        // ---- Scoring ----

        /// <summary>Optional accuracy-gated speed bonus; requires <see cref="RoundDuration"/>.</summary>
        public SpeedBonusSettings? SpeedBonus { get; init; }

        // ---- Game flow ----

        /// <summary>How long the game lasts.</summary>
        public GameLength Length { get; init; } = GameLength.Rounds(10);

        /// <summary>If set, the review screen advances to the next round on its
        /// own after this long (for sessions with no host, such as solo play).
        /// If <c>null</c>, the host advances manually.</summary>
        public TimeSpan? AutoAdvanceAfter { get; init; }

        /// <summary>
        /// Checks that the settings are complete and consistent.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when a rule is missing or contradicts another.</exception>
        public void Validate()
        {
            if (Difficulty == null) throw new ArgumentException("Difficulty is required.", nameof(Difficulty));
            if (DiceRules  == null) throw new ArgumentException("DiceRules is required.", nameof(DiceRules));
            if (Operations == null) throw new ArgumentException("Operations is required.", nameof(Operations));
            if (Length     == null) throw new ArgumentException("Length is required.", nameof(Length));

            if (RoundDuration is { } d && d <= TimeSpan.Zero)
                throw new ArgumentException("RoundDuration must be positive.", nameof(RoundDuration));
            if (TargetHitGraceWindow < TimeSpan.Zero)
                throw new ArgumentException("TargetHitGraceWindow cannot be negative.", nameof(TargetHitGraceWindow));
            if (AutoAdvanceAfter is { } a && a <= TimeSpan.Zero)
                throw new ArgumentException("AutoAdvanceAfter must be positive.", nameof(AutoAdvanceAfter));

            if (AllowDoneButton && Submissions == SubmissionPolicy.Single)
                throw new ArgumentException(
                    "The done button has no effect with single submissions; each submission already locks in.",
                    nameof(AllowDoneButton));

            if (EndWhenAllFinished && Submissions != SubmissionPolicy.Single && !AllowDoneButton)
                throw new ArgumentException(
                    "With resubmits allowed, players can only finish by pressing \"I'm done\", so ending when all have finished needs AllowDoneButton.",
                    nameof(EndWhenAllFinished));

            if (SpeedBonus != null && RoundDuration == null)
                throw new ArgumentException("A speed bonus needs a timed round.", nameof(SpeedBonus));
        }

        // ----------------------------------------------------------------
        //  Presets
        // ----------------------------------------------------------------

        /// <summary>Fast rounds: unlimited resubmits (best counts), and the first exact
        /// hit ends the round after a short grace window. Accurate, fast answers earn a bonus.</summary>
        public static readonly SessionSettings Blitz = new()
        {
            Submissions          = SubmissionPolicy.BestCounts,
            RoundDuration        = TimeSpan.FromSeconds(60),
            EndOnTargetHit       = true,
            TargetHitGraceWindow = TimeSpan.FromSeconds(3),
            SpeedBonus           = new SpeedBonusSettings(scoreThreshold: 90, maxBonus: 20),
        };

        /// <summary>One locked-in answer per round, no timer; the round ends when
        /// everyone has answered. Suited to early or younger players.</summary>
        public static readonly SessionSettings SelfPaced = new()
        {
            Submissions        = SubmissionPolicy.Single,
            RoundDuration      = null,
            EndWhenAllFinished = true,
        };

        /// <summary>Timed rounds with resubmits (best counts) and an optional
        /// "I'm done" button that ends the round early once everyone is done.</summary>
        public static readonly SessionSettings Classic = new()
        {
            Submissions        = SubmissionPolicy.BestCounts,
            AllowDoneButton    = true,
            RoundDuration      = TimeSpan.FromSeconds(90),
            EndWhenAllFinished = true,
        };
    }
}
