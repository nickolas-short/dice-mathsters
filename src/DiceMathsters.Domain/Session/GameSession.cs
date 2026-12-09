using System;
using System.Collections.Generic;
using System.Linq;
using DiceMathsters.Domain.Dice;
using DiceMathsters.Domain.Game;
using DiceMathsters.Domain.Random;
using DiceMathsters.Domain.Time;

namespace DiceMathsters.Domain.Session
{
    /// <summary>
    /// The game session engine: players, the round lifecycle, timers and scoring.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Contains no networking or UI. The same engine runs in-process inside a
    /// Godot game (host or solo) or behind the classroom server. A transport
    /// layer calls the command methods, calls <see cref="Tick"/> regularly so
    /// timers fire, and forwards the events from <see cref="TakeEvents"/>.
    /// </para>
    /// <para>
    /// Player input never throws: <see cref="Submit"/> and <see cref="MarkDone"/>
    /// report problems through <see cref="PlayerActionStatus"/>. Host commands
    /// made in the wrong state (e.g. <see cref="Start"/> twice) throw
    /// <see cref="InvalidOperationException"/>, since they are programming errors.
    /// </para>
    /// <para>Not thread-safe: the host must serialize calls.</para>
    /// </remarks>
    public sealed class GameSession
    {
        private readonly IRandomProvider _random;
        private readonly IClock _clock;
        private readonly List<Player> _players = new();
        private readonly List<RoundResult> _completedRounds = new();
        private readonly List<SessionEvent> _pendingEvents = new();

        private ActiveRound? _round;
        private int _roundNumber;
        private DateTimeOffset? _gameStartedAt;
        private DateTimeOffset? _reviewEndsAt;
        private bool _finishAfterReview;

        /// <summary>The rules this session runs with.</summary>
        public SessionSettings Settings { get; }

        /// <summary>Where the session is in its lifecycle.</summary>
        public SessionState State { get; private set; } = SessionState.Lobby;

        /// <summary>Everyone who has joined, including players who have left.</summary>
        public IReadOnlyList<Player> Players => _players;

        /// <summary>Results of every finished round, in order.</summary>
        public IReadOnlyList<RoundResult> CompletedRounds => _completedRounds;

        /// <summary>The current (or most recent) round number, 1-based; 0 before the game starts.</summary>
        public int RoundNumber => _roundNumber;

        /// <summary>The active round's dice, target and rules, or <c>null</c> when no round is active.</summary>
        public RoundSetup? CurrentRound => _round?.Setup;

        /// <summary>When the active round ends: the earlier of its timer and any
        /// target-hit grace window. <c>null</c> if no round is active or it has no deadline.</summary>
        public DateTimeOffset? RoundEndsAt => _round?.Deadline;

        /// <summary>
        /// Creates a session in the <see cref="SessionState.Lobby"/> state.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when <paramref name="settings"/> are inconsistent.</exception>
        public GameSession(SessionSettings settings, IRandomProvider random, IClock clock)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(random);
            ArgumentNullException.ThrowIfNull(clock);

            settings.Validate();

            Settings = settings;
            _random  = random;
            _clock   = clock;
        }

        // ----------------------------------------------------------------
        //  Snapshots
        // ----------------------------------------------------------------

        /// <summary>
        /// Captures the whole session, so it can be stored or sent and later
        /// rebuilt with <see cref="Restore"/>. Does not apply pending timers
        /// and does not clear pending events; it only reads.
        /// </summary>
        public GameSessionSnapshot ToSnapshot()
        {
            ActiveRoundSnapshot? round = null;
            if (_round != null)
            {
                round = new ActiveRoundSnapshot(
                    _round.Setup,
                    _round.StartedAt,
                    _round.TimerEndsAt,
                    _round.GraceEndsAt,
                    _round.Participants
                        .Select(kv => new ParticipantSnapshot(kv.Key, kv.Value.Submissions.ToList(), kv.Value.Finished))
                        .ToList());
            }

            return new GameSessionSnapshot(
                GameSessionSnapshot.CurrentVersion,
                Settings,
                State,
                _players.Select(p => new PlayerSnapshot(p.Id, p.Name, p.HasLeft)).ToList(),
                _completedRounds.ToList(),
                _roundNumber,
                round,
                _gameStartedAt,
                _reviewEndsAt,
                _finishAfterReview,
                _pendingEvents.ToList());
        }

        /// <summary>
        /// Rebuilds a session from a <see cref="ToSnapshot"/> result. Anything
        /// that fell due while the session was stored (a round timer, say) is
        /// applied by the next command or <see cref="Tick"/>.
        /// </summary>
        /// <param name="snapshot">The stored session.</param>
        /// <param name="random">Rolls the dice for rounds started from now on.</param>
        /// <param name="clock">The clock the restored session runs on.</param>
        /// <exception cref="ArgumentException">Thrown when the snapshot is from an
        /// unsupported version or is inconsistent (for example a round in progress
        /// outside <see cref="SessionState.RoundActive"/>).</exception>
        public static GameSession Restore(GameSessionSnapshot snapshot, IRandomProvider random, IClock clock)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            ValidateSnapshot(snapshot);

            var session = new GameSession(snapshot.Settings, random, clock)
            {
                State = snapshot.State,
            };

            foreach (var p in snapshot.Players)
                session._players.Add(new Player(p.Id, p.Name) { HasLeft = p.HasLeft });

            session._completedRounds.AddRange(snapshot.CompletedRounds);
            session._pendingEvents.AddRange(snapshot.PendingEvents);
            session._roundNumber       = snapshot.RoundNumber;
            session._gameStartedAt     = snapshot.GameStartedAt;
            session._reviewEndsAt      = snapshot.ReviewEndsAt;
            session._finishAfterReview = snapshot.FinishAfterReview;

            if (snapshot.ActiveRound is { } r)
            {
                session._round = new ActiveRound(r.Setup, r.StartedAt, r.TimerEndsAt, r.Participants.Select(p => p.PlayerId))
                {
                    GraceEndsAt = r.GraceEndsAt,
                };

                foreach (var p in r.Participants)
                {
                    var state = session._round.Participants[p.PlayerId];
                    state.Submissions.AddRange(p.Submissions);
                    state.Finished = p.Finished;
                }
            }

            return session;
        }

        private static void ValidateSnapshot(GameSessionSnapshot s)
        {
            if (s.Version != GameSessionSnapshot.CurrentVersion)
                throw new ArgumentException(
                    $"Snapshot version {s.Version} is not supported (expected {GameSessionSnapshot.CurrentVersion}).", nameof(s));
            if (!Enum.IsDefined(s.State))
                throw new ArgumentException($"Unknown session state {s.State}.", nameof(s));

            // Collections can come back null from hand-written JSON; check before using them.
            if (s.Settings == null || s.Players == null || s.CompletedRounds == null || s.PendingEvents == null)
                throw new ArgumentException("Snapshot is missing settings, players, rounds or events.", nameof(s));

            var ids = new HashSet<string>();
            foreach (var p in s.Players)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.Name))
                    throw new ArgumentException("Every player needs an id and a name.", nameof(s));
                if (!ids.Add(p.Id))
                    throw new ArgumentException($"Player '{p.Id}' appears more than once.", nameof(s));
            }

            if (s.RoundNumber < 0)
                throw new ArgumentException("Round number cannot be negative.", nameof(s));
            if (s.CompletedRounds.Count > s.RoundNumber)
                throw new ArgumentException("There are more completed rounds than rounds played.", nameof(s));
            if ((s.State == SessionState.RoundActive) != (s.ActiveRound != null))
                throw new ArgumentException("A round in progress must be present exactly when the state is RoundActive.", nameof(s));
            if (s.State == SessionState.Lobby && (s.RoundNumber != 0 || s.GameStartedAt != null))
                throw new ArgumentException("A session in the lobby cannot have played rounds.", nameof(s));
            if (s.State is SessionState.RoundActive or SessionState.RoundReview
                && (s.RoundNumber < 1 || s.GameStartedAt == null))
                throw new ArgumentException("A game in progress needs a round number and a start time.", nameof(s));

            if (s.ActiveRound is { } r)
            {
                if (r.Setup == null || r.Participants == null)
                    throw new ArgumentException("The round in progress is missing its setup or participants.", nameof(s));

                var seen = new HashSet<string>();
                foreach (var p in r.Participants)
                {
                    if (p == null || p.Submissions == null || p.Submissions.Any(x => x == null))
                        throw new ArgumentException("A round participant is incomplete.", nameof(s));
                    if (!ids.Contains(p.PlayerId))
                        throw new ArgumentException($"Round participant '{p.PlayerId}' is not a player.", nameof(s));
                    if (!seen.Add(p.PlayerId))
                        throw new ArgumentException($"Round participant '{p.PlayerId}' appears more than once.", nameof(s));
                }
            }
        }

        // ----------------------------------------------------------------
        //  Events
        // ----------------------------------------------------------------

        /// <summary>Returns the events raised since the last call, oldest first, and clears them.</summary>
        public IReadOnlyList<SessionEvent> TakeEvents()
        {
            var events = _pendingEvents.ToList();
            _pendingEvents.Clear();
            return events;
        }

        // ----------------------------------------------------------------
        //  Players
        // ----------------------------------------------------------------

        /// <summary>
        /// Adds a player, or brings back a player who left (same <paramref name="playerId"/>).
        /// A player who joins during a round plays from the next round.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the game is finished.</exception>
        /// <exception cref="ArgumentException">Thrown when the id is already in use by a present player.</exception>
        public void AddPlayer(string playerId, string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(playerId);
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            Update();
            if (State == SessionState.Finished)
                throw new InvalidOperationException("The game is finished.");

            var existing = FindPlayer(playerId);
            if (existing != null)
            {
                if (!existing.HasLeft)
                    throw new ArgumentException($"Player '{playerId}' is already in the session.", nameof(playerId));

                existing.HasLeft = false;
                existing.Name    = name;
            }
            else
            {
                _players.Add(new Player(playerId, name));
            }

            Raise(new PlayerJoined(playerId, name));
        }

        /// <summary>
        /// Marks a player as having left. Their results so far are kept. Returns
        /// <c>false</c> if the player is unknown or already gone.
        /// </summary>
        public bool RemovePlayer(string playerId)
        {
            Update();
            var player = FindPlayer(playerId);
            if (player == null || player.HasLeft)
                return false;

            player.HasLeft = true;
            Raise(new PlayerLeft(playerId));

            // The player who left may have been the last one everyone was waiting for.
            CheckAllFinished();
            return true;
        }

        // ----------------------------------------------------------------
        //  Host commands
        // ----------------------------------------------------------------

        /// <summary>Starts the game and its first round.</summary>
        /// <exception cref="InvalidOperationException">Thrown outside the lobby or with no players.</exception>
        public void Start()
        {
            if (State != SessionState.Lobby)
                throw new InvalidOperationException("The game has already started.");
            if (!_players.Any(p => !p.HasLeft))
                throw new InvalidOperationException("At least one player is needed to start.");

            _gameStartedAt = _clock.UtcNow;
            StartRound();
        }

        /// <summary>Ends the active round now (the teacher or host moving the game on).</summary>
        /// <exception cref="InvalidOperationException">Thrown when no round is active.</exception>
        public void EndRound()
        {
            Update();
            if (State != SessionState.RoundActive)
                throw new InvalidOperationException("No round is active.");

            FinishRound(RoundEndReason.EndedByHost);
        }

        /// <summary>Moves from the round review to the next round, or finishes
        /// the game if that was the last round.</summary>
        /// <exception cref="InvalidOperationException">Thrown outside the review state.</exception>
        public void NextRound()
        {
            Update();
            if (State != SessionState.RoundReview)
                throw new InvalidOperationException("Rounds can only be advanced from the review.");

            Advance();
        }

        /// <summary>Ends the game now. A round in progress is ended and its results kept.</summary>
        /// <exception cref="InvalidOperationException">Thrown when the game is already finished.</exception>
        public void EndGame()
        {
            Update();
            if (State == SessionState.Finished)
                throw new InvalidOperationException("The game is already finished.");

            if (State == SessionState.RoundActive)
                FinishRound(RoundEndReason.EndedByHost);

            FinishGame();
        }

        /// <summary>
        /// Applies anything that is due because time has passed: round timers,
        /// target-hit grace windows and auto-advance. Call this regularly
        /// (for example a few times per second). Every other command also does
        /// this first, so late submissions are never accepted.
        /// </summary>
        public void Tick() => Update();

        // ----------------------------------------------------------------
        //  Player commands
        // ----------------------------------------------------------------

        /// <summary>
        /// Submits an expression for the active round. Invalid expressions are
        /// accepted and score 0, like any other submission.
        /// </summary>
        public SubmitOutcome Submit(string playerId, string expression)
        {
            ArgumentNullException.ThrowIfNull(expression);
            Update();

            var status = CheckCanAct(playerId, out var state);
            if (status != PlayerActionStatus.Accepted)
                return new SubmitOutcome(status, null);

            var round   = _round!;
            var now     = _clock.UtcNow;
            var elapsed = now - round.StartedAt;
            var result  = SubmissionEvaluator.Evaluate(expression, round.Setup);

            int bonus = 0;
            if (Settings.SpeedBonus is { } speed && Settings.RoundDuration is { } duration && result.IsValid)
                bonus = speed.BonusFor(result.Score, duration - elapsed, duration);

            var scored = new ScoredSubmission(result, elapsed, bonus);
            state!.Submissions.Add(scored);
            Raise(new PlayerSubmitted(playerId, scored));

            if (Settings.Submissions == SubmissionPolicy.Single)
            {
                state.Finished = true;
                Raise(new PlayerFinished(playerId));
            }

            if (Settings.EndOnTargetHit && round.GraceEndsAt == null && IsExactHit(result, round.Setup))
            {
                round.GraceEndsAt = now + Settings.TargetHitGraceWindow;
                Raise(new TargetHit(playerId, round.Deadline!.Value));
            }

            // A zero grace window, or the last player finishing, ends the round right away.
            Update();
            CheckAllFinished();

            return new SubmitOutcome(PlayerActionStatus.Accepted, scored);
        }

        /// <summary>The player presses "I'm done", locking in their answer for the round.</summary>
        public PlayerActionStatus MarkDone(string playerId)
        {
            Update();
            if (!Settings.AllowDoneButton)
                return PlayerActionStatus.NotAllowed;

            var status = CheckCanAct(playerId, out var state);
            if (status != PlayerActionStatus.Accepted)
                return status;

            state!.Finished = true;
            Raise(new PlayerFinished(playerId));
            CheckAllFinished();
            return PlayerActionStatus.Accepted;
        }

        // ----------------------------------------------------------------
        //  Queries
        // ----------------------------------------------------------------

        /// <summary>
        /// The speed bonus a qualifying submission would earn right now, for
        /// drawing a draining bonus indicator. 0 when there is no bonus or no active round.
        /// </summary>
        public int CurrentAvailableSpeedBonus()
        {
            if (State != SessionState.RoundActive
                || Settings.SpeedBonus is not { } speed
                || Settings.RoundDuration is not { } duration)
                return 0;

            return speed.AvailableBonus(duration - (_clock.UtcNow - _round!.StartedAt), duration);
        }

        /// <summary>Standings across all finished rounds, highest total first.</summary>
        public IReadOnlyList<PlayerStanding> GetStandings()
        {
            return _players
                .Select(p =>
                {
                    var counted = _completedRounds
                        .SelectMany(r => r.Players)
                        .Where(r => r.PlayerId == p.Id && r.Counts)
                        .ToList();

                    return new PlayerStanding(
                        p.Id,
                        p.Name,
                        counted.Sum(r => r.Total),
                        counted.Count,
                        counted.Count == 0 ? 0 : counted.Average(r => r.Counted!.Result.Score),
                        p.HasLeft);
                })
                .OrderByDescending(s => s.TotalPoints)
                .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        // ----------------------------------------------------------------
        //  Internals
        // ----------------------------------------------------------------

        private void Update()
        {
            var now = _clock.UtcNow;

            if (State == SessionState.RoundActive && _round!.Deadline is { } deadline && now >= deadline)
            {
                var reason = _round.GraceEndsAt is { } grace && grace <= deadline
                    ? RoundEndReason.TargetHit
                    : RoundEndReason.TimerExpired;
                FinishRound(reason);
            }

            if (State == SessionState.RoundReview && _reviewEndsAt is { } reviewEnd && now >= reviewEnd)
                Advance();
        }

        private PlayerActionStatus CheckCanAct(string playerId, out PlayerRoundState? state)
        {
            state = null;

            var player = FindPlayer(playerId);
            if (player == null || player.HasLeft)
                return PlayerActionStatus.UnknownPlayer;
            if (State != SessionState.RoundActive)
                return PlayerActionStatus.RoundNotActive;
            if (!_round!.Participants.TryGetValue(playerId, out state))
                return PlayerActionStatus.NotInRound;
            if (state.Finished)
                return PlayerActionStatus.AlreadyFinished;

            return PlayerActionStatus.Accepted;
        }

        private void CheckAllFinished()
        {
            if (State != SessionState.RoundActive || !Settings.EndWhenAllFinished)
                return;

            var present = _round!.Participants
                .Where(kv => FindPlayer(kv.Key) is { HasLeft: false })
                .Select(kv => kv.Value)
                .ToList();

            if (present.Count > 0 && present.All(s => s.Finished))
                FinishRound(RoundEndReason.AllFinished);
        }

        private void StartRound()
        {
            var dice   = DiceSet.RollStandard(_random);
            int target = TargetNumberGenerator.Generate(dice, Settings.Difficulty, _random);
            var setup  = new RoundSetup(dice, target, Settings.DiceRules, Settings.Difficulty, Settings.Operations);

            var now = _clock.UtcNow;
            _roundNumber++;
            _reviewEndsAt = null;
            _round = new ActiveRound(
                setup,
                now,
                Settings.RoundDuration is { } d ? now + d : null,
                _players.Where(p => !p.HasLeft).Select(p => p.Id));

            State = SessionState.RoundActive;
            Raise(new RoundStarted(_roundNumber, setup, now, _round.TimerEndsAt));
        }

        private void FinishRound(RoundEndReason reason)
        {
            var round = _round!;
            var results = round.Participants
                .Select(kv => new RoundPlayerResult(kv.Key, PickCounted(kv.Value.Submissions), kv.Value.Submissions.Count))
                .ToList();

            var result = new RoundResult(_roundNumber, round.Setup, reason, results);
            _completedRounds.Add(result);
            _round = null;

            var now = _clock.UtcNow;
            _finishAfterReview = IsGameOver(now);
            _reviewEndsAt = Settings.AutoAdvanceAfter is { } a ? now + a : null;
            State = SessionState.RoundReview;

            Raise(new RoundEnded(result, _finishAfterReview, _reviewEndsAt));
        }

        private ScoredSubmission? PickCounted(List<ScoredSubmission> submissions)
        {
            if (submissions.Count == 0)
                return null;

            return Settings.Submissions switch
            {
                SubmissionPolicy.LastCounts => submissions[^1],
                // Best total; on a tie the earlier submission wins.
                SubmissionPolicy.BestCounts => submissions.Aggregate((best, s) => s.Total > best.Total ? s : best),
                _ => submissions[0],
            };
        }

        private bool IsGameOver(DateTimeOffset now)
        {
            var length = Settings.Length;
            if (length.RoundCount is { } count)
                return _roundNumber >= count;
            if (length.Duration is { } duration)
                return now - _gameStartedAt!.Value >= duration;
            return false;
        }

        private void Advance()
        {
            if (_finishAfterReview || !_players.Any(p => !p.HasLeft))
                FinishGame();
            else
                StartRound();
        }

        private void FinishGame()
        {
            _round = null;
            _reviewEndsAt = null;
            State = SessionState.Finished;
            Raise(new GameFinished(GetStandings()));
        }

        private static bool IsExactHit(SubmissionResult result, RoundSetup setup)
            => result.IsValid && Math.Abs(result.Value!.Value - setup.Target) < 1e-9;

        private Player? FindPlayer(string playerId) => _players.FirstOrDefault(p => p.Id == playerId);

        private void Raise(SessionEvent e) => _pendingEvents.Add(e);

        // ----------------------------------------------------------------
        //  Round state
        // ----------------------------------------------------------------

        private sealed class ActiveRound
        {
            public RoundSetup Setup { get; }
            public DateTimeOffset StartedAt { get; }
            public DateTimeOffset? TimerEndsAt { get; }
            public DateTimeOffset? GraceEndsAt { get; set; }
            public Dictionary<string, PlayerRoundState> Participants { get; }

            /// <summary>The earlier of the timer and the grace window, if either is set.</summary>
            public DateTimeOffset? Deadline =>
                (TimerEndsAt, GraceEndsAt) switch
                {
                    ({ } t, { } g) => t < g ? t : g,
                    ({ } t, null)  => t,
                    (null, { } g)  => g,
                    _              => null,
                };

            public ActiveRound(RoundSetup setup, DateTimeOffset startedAt, DateTimeOffset? timerEndsAt, IEnumerable<string> playerIds)
            {
                Setup        = setup;
                StartedAt    = startedAt;
                TimerEndsAt  = timerEndsAt;
                Participants = playerIds.ToDictionary(id => id, _ => new PlayerRoundState());
            }
        }

        private sealed class PlayerRoundState
        {
            public List<ScoredSubmission> Submissions { get; } = new();
            public bool Finished { get; set; }
        }
    }
}
