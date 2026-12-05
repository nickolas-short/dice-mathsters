using System;

namespace DiceMathsters.Domain.Time
{
    /// <summary>
    /// Abstraction over the current time, so timed game rules (round timers,
    /// grace windows, speed bonuses) can be tested deterministically.
    /// Same pattern as <see cref="Random.IRandomProvider"/>.
    /// </summary>
    public interface IClock
    {
        /// <summary>The current time, in UTC.</summary>
        DateTimeOffset UtcNow { get; }
    }

    /// <summary>Production <see cref="IClock"/> backed by the system clock.</summary>
    public sealed class SystemClock : IClock
    {
        /// <inheritdoc/>
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Test <see cref="IClock"/> whose time only moves when told to.
    /// </summary>
    public sealed class ManualClock : IClock
    {
        /// <inheritdoc/>
        public DateTimeOffset UtcNow { get; private set; }

        /// <summary>Starts the clock at <paramref name="start"/>, or at a fixed
        /// arbitrary instant when omitted.</summary>
        public ManualClock(DateTimeOffset? start = null)
        {
            UtcNow = start ?? new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
        }

        /// <summary>Moves the clock forward by <paramref name="amount"/>.</summary>
        public void Advance(TimeSpan amount)
        {
            if (amount < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(amount), "Time cannot move backwards.");

            UtcNow += amount;
        }
    }
}
