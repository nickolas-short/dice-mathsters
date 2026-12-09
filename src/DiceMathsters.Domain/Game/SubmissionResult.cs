using System;
using System.Text.Json.Serialization;

namespace DiceMathsters.Domain.Game
{
    /// <summary>
    /// Why a submission was rejected. Lets clients and metrics distinguish
    /// kinds of mistakes without parsing <see cref="SubmissionResult.FailureReason"/>.
    /// </summary>
    public enum SubmissionFailure
    {
        /// <summary>The submission was accepted.</summary>
        None,

        /// <summary>The expression could not be tokenized or parsed.</summary>
        Syntax,

        /// <summary>The numbers used do not match the rolled dice under the round's rules.</summary>
        DiceUsage,

        /// <summary>The expression uses an operator that is not allowed this round.</summary>
        DisallowedOperation,

        /// <summary>The expression is well-formed but has no usable value
        /// (division by zero, a non-real power, or an overflow to infinity).</summary>
        InvalidMath
    }

    /// <summary>
    /// The outcome of scoring one student submission against a <see cref="RoundSetup"/>.
    /// Immutable.
    /// </summary>
    public sealed class SubmissionResult
    {
        /// <summary>The expression exactly as submitted.</summary>
        public string Expression { get; }

        /// <summary>Whether the submission was accepted and scored.</summary>
        public bool IsValid => Failure == SubmissionFailure.None;

        /// <summary>The category of failure, or <see cref="SubmissionFailure.None"/> on success.</summary>
        public SubmissionFailure Failure { get; }

        /// <summary>A human-readable explanation of the failure; <c>null</c> on success.</summary>
        public string? FailureReason { get; }

        /// <summary>The evaluated value of the expression; <c>null</c> when invalid.</summary>
        public double? Value { get; }

        /// <summary>The score awarded: in [<see cref="RoundScorer.MinScore"/>,
        /// <see cref="RoundScorer.MaxScore"/>] when valid, otherwise
        /// <see cref="RoundScorer.InvalidScore"/>.</summary>
        public int Score { get; }

        [JsonConstructor]
        private SubmissionResult(string expression, SubmissionFailure failure,
            string? failureReason, double? value, int score)
        {
            ArgumentNullException.ThrowIfNull(expression);
            if ((failure == SubmissionFailure.None) != value.HasValue)
                throw new ArgumentException("A valid result needs a value, and a failed one must not have one.", nameof(value));

            Expression    = expression;
            Failure       = failure;
            FailureReason = failureReason;
            Value         = value;
            Score         = score;
        }

        /// <summary>Creates an accepted, scored result.</summary>
        public static SubmissionResult Ok(string expression, double value, int score)
        {
            ArgumentNullException.ThrowIfNull(expression);

            return new(expression, SubmissionFailure.None, null, value, score);
        }

        /// <summary>Creates a rejected result, scored as <see cref="RoundScorer.InvalidScore"/>.</summary>
        public static SubmissionResult Fail(string expression, SubmissionFailure failure, string reason)
        {
            ArgumentNullException.ThrowIfNull(expression);
            if (failure == SubmissionFailure.None)
                throw new ArgumentException("A failed result needs a failure category.", nameof(failure));
            if (string.IsNullOrWhiteSpace(reason))
                throw new ArgumentException("Failure reason must not be empty.", nameof(reason));

            return new(expression, failure, reason, null, RoundScorer.InvalidScore);
        }

        public override string ToString() =>
            IsValid ? $"Valid: {Value} (score {Score})" : $"Invalid ({Failure}): {FailureReason}";
    }
}
