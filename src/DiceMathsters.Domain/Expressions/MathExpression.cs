using System.Collections.Generic;

namespace DiceMathsters.Domain.Expressions
{
    public enum OperatorType
    {
        Add,
        Subtract,
        Multiply,
        Divide,
        Power
    }

    internal abstract class MathExpression
    {
        internal abstract double Evaluate();

        /// <summary>
        /// Adds every binary operator used anywhere in this expression tree to
        /// <paramref name="operators"/>. Implicit multiplication (e.g. <c>(4)(6)</c>)
        /// appears as <see cref="OperatorType.Multiply"/>. Unary negation is not a
        /// binary operator and is not reported.
        /// </summary>
        internal abstract void CollectOperators(ISet<OperatorType> operators);
    }
}
