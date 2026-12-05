using DiceMathsters.Application.Handlers;
using DiceMathsters.Domain.Game;
using DiceMathsters.Domain.Random;
using Xunit;

namespace DiceMathsters.Application.Tests
{
    public class SubmitExpressionHandlerTests
    {
        // Dice roll as D4=3, D6=5, D8=7, D10=9, D12=11, D20=15; the 7th value feeds the target.
        private static RoundSetup Round() =>
            RoundSetupHandler.Setup(
                DifficultyProfile.Standard,
                ValidationRules.Strict,
                AllowedOperations.Standard,
                new FixedRandomProvider(3, 5, 7, 9, 11, 15, 10));

        [Fact]
        public void Submit_ValidExpression_IsScoredAgainstRoundTarget()
        {
            var round = Round();

            var result = SubmitExpressionHandler.Submit("3+5+7+9+11+15", round);

            Assert.True(result.IsValid, result.FailureReason);
            Assert.Equal(50, result.Value);
            Assert.Equal(RoundScorer.ScoreSubmission(round.Target, 50), result.Score);
        }

        [Fact]
        public void Submit_InvalidExpression_ReturnsFailureInsteadOfThrowing()
        {
            var result = SubmitExpressionHandler.Submit("3 +", Round());

            Assert.False(result.IsValid);
            Assert.Equal(SubmissionFailure.Syntax, result.Failure);
            Assert.Equal(RoundScorer.InvalidScore, result.Score);
        }

        [Fact]
        public void Submit_NullArguments_Throw()
        {
            Assert.Throws<ArgumentNullException>(() => SubmitExpressionHandler.Submit(null!, Round()));
            Assert.Throws<ArgumentNullException>(() => SubmitExpressionHandler.Submit("3", null!));
        }
    }
}
