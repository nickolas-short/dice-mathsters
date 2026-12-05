using DiceMathsters.Domain.Game;

namespace DiceMathsters.Application.Handlers
{
    /// <summary>
    /// Scores a student's submitted expression for a round. Server-side only:
    /// clients send the expression text, and the server returns the result.
    /// </summary>
    public static class SubmitExpressionHandler
    {
        /// <summary>
        /// Checks, evaluates and scores <paramref name="expression"/> against
        /// <paramref name="round"/>. Bad submissions come back as a failed
        /// <see cref="SubmissionResult"/> rather than throwing.
        /// </summary>
        public static SubmissionResult Submit(string expression, RoundSetup round)
        {
            ArgumentNullException.ThrowIfNull(expression);
            ArgumentNullException.ThrowIfNull(round);

            return SubmissionEvaluator.Evaluate(expression, round);
        }
    }
}
