using System.Collections.Generic;

namespace DiceMathsters.Domain.Expressions
{
    internal class UnaryMathExpression : MathExpression
    {
        internal float Value { get; }

        internal UnaryMathExpression(int value)
        {
            Value = value;
        }

        internal override double Evaluate() => Value;

        internal override void CollectOperators(ISet<OperatorType> operators)
        {
            // A literal number contains no operators.
        }
    }
}