using DiceMathsters.Domain.Game;
using DiceMathsters.Domain.Session;

namespace DiceMathsters.Application.Sessions
{
    /// <summary>
    /// What one viewer is allowed to see of the session right now. Send it to a
    /// player when they join or reconnect, so they can catch up; after that,
    /// the events keep them current.
    /// </summary>
    /// <param name="State">Where the session is in its lifecycle.</param>
    /// <param name="Settings">The rules the session runs with.</param>
    /// <param name="RoundNumber">The current (or most recent) round number; 0 before the game starts.</param>
    /// <param name="CurrentRound">The active round's dice, target and rules, or <c>null</c>.</param>
    /// <param name="RoundEndsAt">When the active round ends, or <c>null</c>.</param>
    /// <param name="ReviewEndsAt">When the review auto-advances, or <c>null</c>.</param>
    /// <param name="AvailableSpeedBonus">The speed bonus a qualifying answer would earn right now.</param>
    /// <param name="Players">Everyone in the session, with their progress in the active round.</param>
    /// <param name="CompletedRounds">Results of every finished round.</param>
    /// <param name="Standings">Standings across finished rounds, highest total first.</param>
    public sealed record SessionView(
        SessionState State,
        SessionSettings Settings,
        int RoundNumber,
        RoundSetup? CurrentRound,
        DateTimeOffset? RoundEndsAt,
        DateTimeOffset? ReviewEndsAt,
        int AvailableSpeedBonus,
        IReadOnlyList<PlayerView> Players,
        IReadOnlyList<RoundResult> CompletedRounds,
        IReadOnlyList<PlayerStanding> Standings)
    {
        /// <summary>
        /// Builds the view of <paramref name="session"/> for <paramref name="viewer"/>.
        /// Hides other players' submissions in the active round, by the same
        /// rules as <see cref="EventVisibility"/>.
        /// </summary>
        public static SessionView Create(GameSession session, Viewer viewer)
        {
            ArgumentNullException.ThrowIfNull(session);
            ArgumentNullException.ThrowIfNull(viewer);

            var snapshot = session.ToSnapshot();
            var participants = snapshot.ActiveRound?.Participants.ToDictionary(p => p.PlayerId)
                ?? new Dictionary<string, ParticipantSnapshot>();

            var players = snapshot.Players
                .Select(p =>
                {
                    participants.TryGetValue(p.Id, out var round);
                    bool canSee = viewer.IsHost || viewer.PlayerId == p.Id;
                    return new PlayerView(
                        p.Id,
                        p.Name,
                        p.HasLeft,
                        round != null,
                        round?.Submissions.Count ?? 0,
                        round?.Finished ?? false,
                        canSee && round != null ? round.Submissions : null);
                })
                .ToList();

            return new SessionView(
                snapshot.State,
                snapshot.Settings,
                snapshot.RoundNumber,
                session.CurrentRound,
                session.RoundEndsAt,
                snapshot.ReviewEndsAt,
                session.CurrentAvailableSpeedBonus(),
                players,
                snapshot.CompletedRounds,
                session.GetStandings());
        }
    }

    /// <summary>One player as a viewer sees them.</summary>
    /// <param name="PlayerId">The player.</param>
    /// <param name="Name">Their display name.</param>
    /// <param name="HasLeft">Whether they have left.</param>
    /// <param name="InCurrentRound">False when there is no active round, or they joined
    /// during it and play from the next one.</param>
    /// <param name="SubmissionCount">How many submissions they have made in the active round.</param>
    /// <param name="Finished">Whether they have locked in their answer for the active round.</param>
    /// <param name="Submissions">Their submissions in the active round, oldest first; <c>null</c>
    /// when the viewer may not see them (another player's answers) or they are not in the round.</param>
    public sealed record PlayerView(
        string PlayerId,
        string Name,
        bool HasLeft,
        bool InCurrentRound,
        int SubmissionCount,
        bool Finished,
        IReadOnlyList<ScoredSubmission>? Submissions);
}
