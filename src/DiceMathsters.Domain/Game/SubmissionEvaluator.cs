using System;
using System.Collections.Generic;
using System.Linq;
using DiceMathsters.Domain.Exceptions;
using DiceMathsters.Domain.Expressions;
using DiceMathsters.Domain.Tokenizer;

namespace DiceMathsters.Domain.Game
{
    /// <summary>
    /// Runs a student's submitted expression through the full server-side
    /// pipeline for a round: tokenize, parse, check dice usage, check allowed
    /// operations, evaluate, and score.
    /// </summary>
    /// <remarks>
    /// Never throws for a bad submission. Every way a student's input can be
    /// wrong comes back as a failed <see cref="SubmissionResult"/> with a
    /// <see cref="SubmissionFailure"/> category.
    /// </remarks>
    public static class SubmissionEvaluator
    {
        /// <summary>
        /// Evaluates and scores <paramref name="expression"/> against <paramref name="round"/>.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown if either argument is null.</exception>
        public static SubmissionResult Evaluate(string expression, RoundSetup round)
        {
            if (expression == null) throw new ArgumentNullException(nameof(expression));
            if (round      == null) throw new ArgumentNullException(nameof(round));

            // 1. Syntax: tokenize and build the expression tree.
            IReadOnlyList<Token> tokens;
            MathExpression tree;
            try
            {
                tokens = StringTokenizer.Tokenize(expression);
                tree   = new ExpressionBuilder().Build(tokens);
            }
            catch (ExpressionException ex)
            {
                return SubmissionResult.Fail(expression, SubmissionFailure.Syntax,
                    $"Expression could not be parsed: {ex.Message}");
            }

            // 2. Dice usage.
            var diceCheck = ExpressionValidator.Validate(tokens, round.Dice, round.Rules);
            if (!diceCheck.IsValid)
                return SubmissionResult.Fail(expression, SubmissionFailure.DiceUsage,
                    diceCheck.FailureReason!);

            // 3. Allowed operations (checked on the tree, so implicit
            //    multiplication counts as multiplication).
            var used = new HashSet<OperatorType>();
            tree.CollectOperators(used);
            var disallowed = used.Where(op => !round.Operations.IsAllowed(op))
                                 .OrderBy(op => op)
                                 .ToList();
            if (disallowed.Count > 0)
                return SubmissionResult.Fail(expression, SubmissionFailure.DisallowedOperation,
                    $"These operations are not allowed this round: {string.Join(", ", disallowed.Select(Describe))}.");

            // 4. Evaluate.
            double value;
            try
            {
                value = tree.Evaluate();
            }
            catch (DivideByZeroException)
            {
                return SubmissionResult.Fail(expression, SubmissionFailure.InvalidMath,
                    "The expression divides by zero.");
            }

            if (double.IsNaN(value))
                return SubmissionResult.Fail(expression, SubmissionFailure.InvalidMath,
                    "The expression does not produce a real number.");
            if (double.IsInfinity(value))
                return SubmissionResult.Fail(expression, SubmissionFailure.InvalidMath,
                    "The expression's result is too large.");

            // 5. Score.
            return SubmissionResult.Ok(expression, value,
                RoundScorer.ScoreSubmission(round.Target, value));
        }

        private static string Describe(OperatorType op) => op switch
        {
            OperatorType.Add      => "addition",
            OperatorType.Subtract => "subtraction",
            OperatorType.Multiply => "multiplication",
            OperatorType.Divide   => "division",
            OperatorType.Power    => "exponentiation",
            _ => op.ToString()
        };
    }
}
