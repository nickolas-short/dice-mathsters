using DiceMathsters.Domain.Session;

namespace DiceMathsters.Application.Sessions
{
    /// <summary>Whether a <see cref="SessionCommand"/> was carried out.</summary>
    public enum CommandStatus
    {
        /// <summary>The command was carried out. A submission may still be invalid and score 0.</summary>
        Accepted,

        /// <summary>The command was refused and the session did not change
        /// (apart from timers that fell due, whose events are still returned).</summary>
        Rejected
    }

    /// <summary>Why a command was rejected.</summary>
    public enum CommandRejection
    {
        /// <summary>The command was not rejected.</summary>
        None,

        /// <summary>The command is not allowed in the session's current state
        /// (for example starting a game that has already started).</summary>
        InvalidState,

        /// <summary>The command's data is invalid (for example a blank player id,
        /// or an id already used by a player who is present).</summary>
        InvalidArgument,

        /// <summary>The player is not in the session, or has already left.</summary>
        UnknownPlayer,

        /// <summary>A player action was refused; see <see cref="CommandResult.PlayerStatus"/>.</summary>
        PlayerActionRefused
    }

    /// <summary>The outcome of <see cref="GameSessionService.Handle"/>.</summary>
    /// <param name="Status">Whether the command was carried out.</param>
    /// <param name="Rejection">Why it was rejected, or <see cref="CommandRejection.None"/>.</param>
    /// <param name="Error">A human-readable reason when rejected, for logs and debugging.</param>
    /// <param name="PlayerStatus">For player commands, the engine's status for the action.</param>
    /// <param name="Submission">For an accepted submission, how it was scored.</param>
    /// <param name="Events">Every event raised while handling the command (including
    /// timers that fell due first), oldest first. Forward these to clients.</param>
    public sealed record CommandResult(
        CommandStatus Status,
        CommandRejection Rejection,
        string? Error,
        PlayerActionStatus? PlayerStatus,
        ScoredSubmission? Submission,
        IReadOnlyList<SessionEvent> Events)
    {
        /// <summary>True when the command was carried out.</summary>
        public bool IsAccepted => Status == CommandStatus.Accepted;
    }
}
