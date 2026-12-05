using System;
using DiceMathsters.Domain.Dice;
using DiceMathsters.Domain.Expressions;
using DiceMathsters.Domain.Game;
using Xunit;

namespace DiceMathsters.Domain.Tests.Game
{
    public class SubmissionEvaluatorTests
    {
        // Dice: D4=2, D6=3, D8=4, D10=5, D12=6, D20=10. Sum = 30.
        private const int Target = 30;

        private static RoundSetup Round(ValidationRules rules, AllowedOperations ops)
        {
            var dice = DiceSet.FromRolls(new[]
            {
                DiceRoll.FromValue(DiceType.D4, 2),
                DiceRoll.FromValue(DiceType.D6, 3),
                DiceRoll.FromValue(DiceType.D8, 4),
                DiceRoll.FromValue(DiceType.D10, 5),
                DiceRoll.FromValue(DiceType.D12, 6),
                DiceRoll.FromValue(DiceType.D20, 10),
            });
            return new RoundSetup(dice, Target, rules, DifficultyProfile.Standard, ops);
        }

        private static readonly AllowedOperations AddMultiplyOnly =
            new(addition: true, subtraction: false, multiplication: true,
                division: false, exponentiation: false);

        // ================================================================
        //  Valid submissions
        // ================================================================

        [Fact]
        public void PerfectMatch_ScoresMax()
        {
            var result = SubmissionEvaluator.Evaluate(
                "2+3+4+5+6+10", Round(ValidationRules.Strict, AllowedOperations.Standard));

            Assert.True(result.IsValid);
            Assert.Equal(SubmissionFailure.None, result.Failure);
            Assert.Null(result.FailureReason);
            Assert.Equal(30, result.Value);
            Assert.Equal(RoundScorer.MaxScore, result.Score);
        }

        [Fact]
        public void NearMiss_ScoreMatchesRoundScorer()
        {
            var result = SubmissionEvaluator.Evaluate(
                "2*3+4+5+6+10", Round(ValidationRules.Strict, AllowedOperations.Standard));

            Assert.True(result.IsValid);
            Assert.Equal(31, result.Value);
            Assert.Equal(RoundScorer.ScoreSubmission(Target, 31), result.Score);
        }

        [Fact]
        public void KeepsOriginalExpressionText()
        {
            const string expr = " 2 + 3 ";
            var result = SubmissionEvaluator.Evaluate(
                expr, Round(ValidationRules.SubsetAllowed, AllowedOperations.Standard));

            Assert.Equal(expr, result.Expression);
        }

        // ================================================================
        //  Syntax
        // ================================================================

        [Theory]
        [InlineData("2 +")]
        [InlineData("2 @ 3")]
        [InlineData("(2 + 3")]
        [InlineData("")]
        public void BadSyntax_FailsAsSyntax(string expr)
        {
            var result = SubmissionEvaluator.Evaluate(
                expr, Round(ValidationRules.SubsetAllowed, AllowedOperations.Full));

            Assert.False(result.IsValid);
            Assert.Equal(SubmissionFailure.Syntax, result.Failure);
            Assert.Equal(RoundScorer.InvalidScore, result.Score);
            Assert.Null(result.Value);
        }

        // ================================================================
        //  Dice usage
        // ================================================================

        [Theory]
        [InlineData("7")]                   // not rolled
        [InlineData("2+3+4+5+6")]           // missing the 10 under Strict
        [InlineData("2+2+3+4+5+6+10")]      // 2 used twice under Strict
        public void WrongDice_FailsAsDiceUsage(string expr)
        {
            var result = SubmissionEvaluator.Evaluate(
                expr, Round(ValidationRules.Strict, AllowedOperations.Standard));

            Assert.Equal(SubmissionFailure.DiceUsage, result.Failure);
            Assert.Equal(RoundScorer.InvalidScore, result.Score);
        }

        [Fact]
        public void ValueNotRolled_SaysSo()
        {
            var result = SubmissionEvaluator.Evaluate(
                "99", Round(ValidationRules.SubsetAllowed, AllowedOperations.Standard));

            Assert.Equal("The value 99 was not rolled.", result.FailureReason);
        }

        [Fact]
        public void ValueOverused_SaysSo()
        {
            var result = SubmissionEvaluator.Evaluate(
                "2+2", Round(ValidationRules.SubsetAllowed, AllowedOperations.Standard));

            Assert.Contains("used more times", result.FailureReason);
        }

        // ================================================================
        //  Allowed operations
        // ================================================================

        [Theory]
        [InlineData("2*3")]
        [InlineData("2/3")]
        [InlineData("(2)(3)")]   // implicit multiplication still counts
        [InlineData("2(3+4)")]
        public void AddSubtractOnly_RejectsMultiplyAndDivide(string expr)
        {
            var result = SubmissionEvaluator.Evaluate(
                expr, Round(ValidationRules.SubsetAllowed, AllowedOperations.AddSubtract));

            Assert.Equal(SubmissionFailure.DisallowedOperation, result.Failure);
        }

        [Fact]
        public void StandardOps_RejectsExponentiation()
        {
            var result = SubmissionEvaluator.Evaluate(
                "2^3", Round(ValidationRules.SubsetAllowed, AllowedOperations.Standard));

            Assert.Equal(SubmissionFailure.DisallowedOperation, result.Failure);
            Assert.Contains("exponentiation", result.FailureReason);
        }

        [Fact]
        public void OperatorNestedInParentheses_IsStillDetected()
        {
            var result = SubmissionEvaluator.Evaluate(
                "2+(3+(4*5))", Round(ValidationRules.SubsetAllowed, AllowedOperations.AddSubtract));

            Assert.Equal(SubmissionFailure.DisallowedOperation, result.Failure);
        }

        [Fact]
        public void BinaryMinus_IsSubtraction()
        {
            var result = SubmissionEvaluator.Evaluate(
                "5-2", Round(ValidationRules.SubsetAllowed, AddMultiplyOnly));

            Assert.Equal(SubmissionFailure.DisallowedOperation, result.Failure);
            Assert.Contains("subtraction", result.FailureReason);
        }

        [Theory]
        [InlineData("5*-2", -10)]
        [InlineData("5*(-2)", -10)]
        [InlineData("-(3+4)", -7)]
        public void UnaryNegation_IsAllowedWithoutSubtraction(string expr, double expected)
        {
            var result = SubmissionEvaluator.Evaluate(
                expr, Round(ValidationRules.SubsetAllowed, AddMultiplyOnly));

            Assert.True(result.IsValid, result.FailureReason);
            Assert.Equal(expected, result.Value);
        }

        // ================================================================
        //  Invalid math
        // ================================================================

        [Fact]
        public void DivideByZero_FailsAsInvalidMath()
        {
            var result = SubmissionEvaluator.Evaluate(
                "5/(3-3)", Round(ValidationRules.Relaxed, AllowedOperations.Standard));

            Assert.Equal(SubmissionFailure.InvalidMath, result.Failure);
        }

        [Fact]
        public void NonRealPower_FailsAsInvalidMath()
        {
            // (2-4)^(3/6) = (-2)^0.5 -> NaN
            var result = SubmissionEvaluator.Evaluate(
                "(2-4)^(3/6)", Round(ValidationRules.SubsetAllowed, AllowedOperations.Full));

            Assert.Equal(SubmissionFailure.InvalidMath, result.Failure);
            Assert.Equal(RoundScorer.InvalidScore, result.Score);
        }

        [Fact]
        public void OverflowToInfinity_FailsAsInvalidMath()
        {
            // 10^(5^6) = 10^15625 -> +Infinity
            var result = SubmissionEvaluator.Evaluate(
                "10^(5^6)", Round(ValidationRules.SubsetAllowed, AllowedOperations.Full));

            Assert.Equal(SubmissionFailure.InvalidMath, result.Failure);
        }

        // ================================================================
        //  Arguments
        // ================================================================

        [Fact]
        public void NullExpression_Throws()
        {
            Assert.Throws<ArgumentNullException>(() =>
                SubmissionEvaluator.Evaluate(null!, Round(ValidationRules.Strict, AllowedOperations.Standard)));
        }

        [Fact]
        public void NullRound_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => SubmissionEvaluator.Evaluate("2+3", null!));
        }

        // ================================================================
        //  Supporting changes
        // ================================================================

        [Theory]
        [InlineData(OperatorType.Add, true)]
        [InlineData(OperatorType.Subtract, false)]
        [InlineData(OperatorType.Multiply, true)]
        [InlineData(OperatorType.Divide, false)]
        [InlineData(OperatorType.Power, false)]
        public void AllowedOperations_IsAllowed_MatchesFlags(OperatorType op, bool expected)
        {
            Assert.Equal(expected, AddMultiplyOnly.IsAllowed(op));
        }

        [Fact]
        public void RoundScorer_NaNResult_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => RoundScorer.ScoreSubmission(10, double.NaN));
        }
    }
}
