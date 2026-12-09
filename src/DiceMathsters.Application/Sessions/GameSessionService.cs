using DiceMathsters.Domain.Random;
using DiceMathsters.Domain.Session;
using DiceMathsters.Domain.Time;

namespace DiceMathsters.Application.Sessions
{
    /// <summary>
    /// The application-layer entry point to a running game: wraps one
    /// <see cref="GameSession"/>, handles <see cref="SessionCommand"/>s and
    /// saves or restores the session.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A transport (the classroom server, or a Godot host) turns network or UI
    /// input into commands, calls <see cref="Handle"/>, and delivers the
    /// returned <see cref="CommandResult.Messages"/> to their audiences. Unlike the engine, <see cref="Handle"/> never throws
    /// for a bad command: commands arrive from outside, so a host command in
    /// the wrong state comes back as <see cref="CommandStatus.Rejected"/>
    /// rather than an exception.
    /// </para>
    /// <para>
    /// Thread-safe: calls are serialized with a lock, so a server can call
    /// it from several connections at once. Read session state through
    /// <see cref="Query{T}"/> so reads are serialized too.
    /// </para>
    /// </remarks>
    public sealed class GameSessionService
    {
        private readonly object _gate = new();
        private readonly GameSession _session;

        /// <summary>Wraps an existing session. Do not use it directly afterwards.</summary>
        public GameSessionService(GameSession session)
        {
            ArgumentNullException.ThrowIfNull(session);
            _session = session;
        }

        /// <summary>Creates a new session in the lobby.</summary>
        /// <exception cref="ArgumentException">Thrown when <paramref name="settings"/> are inconsistent.</exception>
        public static GameSessionService Create(SessionSettings settings, IRandomProvider random, IClock clock)
            => new(new GameSession(settings, random, clock));

        /// <summary>Rebuilds a session from a snapshot taken with <see cref="ToSnapshot"/>.</summary>
        /// <exception cref="ArgumentException">Thrown when the snapshot is unsupported or inconsistent.</exception>
        public static GameSessionService Restore(GameSessionSnapshot snapshot, IRandomProvider random, IClock clock)
            => new(GameSession.Restore(snapshot, random, clock));

        /// <summary>Rebuilds a session from JSON written by <see cref="ToJson"/>.</summary>
        /// <exception cref="System.Text.Json.JsonException">Thrown when the JSON is malformed or describes invalid data.</exception>
        /// <exception cref="ArgumentException">Thrown when the snapshot is unsupported or inconsistent.</exception>
        public static GameSessionService FromJson(string json, IRandomProvider random, IClock clock)
            => Restore(SessionJson.DeserializeSnapshot(json), random, clock);

        // ----------------------------------------------------------------
        //  Commands
        // ----------------------------------------------------------------

        /// <summary>
        /// Carries out <paramref name="command"/> and returns its outcome with
        /// every event it raised. Anything already due (a round timer, say)
        /// is applied first, and its events are included even when the command
        /// itself is rejected.
        /// </summary>
        public CommandResult Handle(SessionCommand command)
        {
            ArgumentNullException.ThrowIfNull(command);

            lock (_gate)
            {
                try
                {
                    return command switch
                    {
                        AddPlayerCommand c        => HandleAddPlayer(c),
                        RemovePlayerCommand c     => HandleRemovePlayer(c),
                        StartGameCommand          => Run(_session.Start),
                        EndRoundCommand           => Run(_session.EndRound),
                        NextRoundCommand          => Run(_session.NextRound),
                        EndGameCommand            => Run(_session.EndGame),
                        TickCommand               => Run(_session.Tick),
                        SubmitExpressionCommand c => HandleSubmit(c),
                        MarkDoneCommand c         => HandleMarkDone(c),
                        _ => Rejected(CommandRejection.InvalidArgument, $"Unknown command '{command.GetType().Name}'."),
                    };
                }
                catch (InvalidOperationException ex)
                {
                    return Rejected(CommandRejection.InvalidState, ex.Message);
                }
                catch (ArgumentException ex)
                {
                    return Rejected(CommandRejection.InvalidArgument, ex.Message);
                }
            }
        }

        /// <summary>Applies due timers and returns the messages for the events they raised.
        /// Shorthand for handling a <see cref="TickCommand"/>.</summary>
        public IReadOnlyList<SessionMessage> Tick() => Handle(new TickCommand()).Messages;

        // ----------------------------------------------------------------
        //  State
        // ----------------------------------------------------------------

        /// <summary>
        /// Reads session state under the service's lock, for example
        /// <c>service.Query(s => s.GetStandings())</c>. Do not keep the
        /// session or call commands on it from <paramref name="read"/>.
        /// </summary>
        public T Query<T>(Func<GameSession, T> read)
        {
            ArgumentNullException.ThrowIfNull(read);
            lock (_gate)
                return read(_session);
        }

        /// <summary>
        /// What <paramref name="viewer"/> may see of the session right now. Send it
        /// to a player who joins or reconnects so they can catch up.
        /// </summary>
        public SessionView GetView(Viewer viewer)
        {
            ArgumentNullException.ThrowIfNull(viewer);
            lock (_gate)
                return SessionView.Create(_session, viewer);
        }

        /// <summary>
        /// Captures the whole session; see <see cref="GameSession.ToSnapshot"/>.
        /// The snapshot holds every player's answers, so it is for saving the
        /// game or handing it to another host, not for sending to clients
        /// (use <see cref="GetView"/> for that).
        /// </summary>
        public GameSessionSnapshot ToSnapshot()
        {
            lock (_gate)
                return _session.ToSnapshot();
        }

        /// <summary>Captures the whole session as JSON, for saving or handing over to another host.</summary>
        public string ToJson() => SessionJson.Serialize(ToSnapshot());

        // ----------------------------------------------------------------
        //  Handlers
        // ----------------------------------------------------------------

        private CommandResult HandleAddPlayer(AddPlayerCommand c)
        {
            _session.AddPlayer(c.PlayerId, c.Name);
            return Accepted();
        }

        private CommandResult HandleRemovePlayer(RemovePlayerCommand c)
        {
            return _session.RemovePlayer(c.PlayerId)
                ? Accepted()
                : Rejected(CommandRejection.UnknownPlayer, $"Player '{c.PlayerId}' is not in the session.");
        }

        private CommandResult HandleSubmit(SubmitExpressionCommand c)
        {
            if (c.Expression == null)
                return Rejected(CommandRejection.InvalidArgument, "Expression is required.");

            var outcome = _session.Submit(c.PlayerId, c.Expression);
            return FromPlayerStatus(outcome.Status, outcome.Submission);
        }

        private CommandResult HandleMarkDone(MarkDoneCommand c)
            => FromPlayerStatus(_session.MarkDone(c.PlayerId), null);

        private CommandResult Run(Action action)
        {
            action();
            return Accepted();
        }

        private CommandResult FromPlayerStatus(PlayerActionStatus status, ScoredSubmission? submission)
        {
            if (status == PlayerActionStatus.Accepted)
                return Accepted(status, submission);

            var rejection = status == PlayerActionStatus.UnknownPlayer
                ? CommandRejection.UnknownPlayer
                : CommandRejection.PlayerActionRefused;
            return Result(CommandStatus.Rejected, rejection, Describe(status), status, null);
        }

        private CommandResult Accepted(PlayerActionStatus? status = null, ScoredSubmission? submission = null)
            => Result(CommandStatus.Accepted, CommandRejection.None, null, status, submission);

        private CommandResult Rejected(CommandRejection rejection, string error)
            => Result(CommandStatus.Rejected, rejection, error, null, null);

        private CommandResult Result(CommandStatus status, CommandRejection rejection, string? error,
            PlayerActionStatus? playerStatus, ScoredSubmission? submission)
        {
            var events = _session.TakeEvents();
            return new CommandResult(status, rejection, error, playerStatus, submission, events, EventVisibility.Route(events));
        }

        private static string Describe(PlayerActionStatus status) => status switch
        {
            PlayerActionStatus.RoundNotActive  => "No round is accepting submissions.",
            PlayerActionStatus.UnknownPlayer   => "The player is not in the session.",
            PlayerActionStatus.NotInRound      => "The player joined mid-round and plays from the next round.",
            PlayerActionStatus.AlreadyFinished => "The player has already locked in their answer.",
            PlayerActionStatus.NotAllowed      => "This session does not allow that action.",
            _                                  => status.ToString(),
        };
    }
}
