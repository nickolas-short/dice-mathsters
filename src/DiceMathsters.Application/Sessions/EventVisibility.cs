using DiceMathsters.Domain.Session;

namespace DiceMathsters.Application.Sessions
{
    /// <summary>Who an outgoing <see cref="SessionMessage"/> is for.</summary>
    public enum AudienceKind
    {
        /// <summary>The host and every player.</summary>
        Everyone,

        /// <summary>The host only (the teacher, or whoever runs the session).</summary>
        Host,

        /// <summary>One player: <see cref="Audience.PlayerId"/>.</summary>
        Player,

        /// <summary>Every player except <see cref="Audience.PlayerId"/>; not the host.</summary>
        OtherPlayers
    }

    /// <summary>
    /// Who a message is for. The transport maps this to its own connections
    /// (SignalR connections, Godot peers); the audiences never overlap, so
    /// a connection that is only a player or only the host gets each event once.
    /// </summary>
    /// <remarks>
    /// When one connection is both host and a player (a Godot host who also
    /// plays), the transport should deliver only the player messages to it,
    /// so the host does not see other players' answers mid-round.
    /// </remarks>
    public sealed record Audience(AudienceKind Kind, string? PlayerId)
    {
        /// <summary>The host and every player.</summary>
        public static Audience Everyone { get; } = new(AudienceKind.Everyone, null);

        /// <summary>The host only.</summary>
        public static Audience Host { get; } = new(AudienceKind.Host, null);

        /// <summary>One player.</summary>
        public static Audience Player(string playerId) => new(AudienceKind.Player, playerId);

        /// <summary>Every player except <paramref name="playerId"/> (not the host).</summary>
        public static Audience OtherPlayers(string playerId) => new(AudienceKind.OtherPlayers, playerId);

        /// <summary>Whether <paramref name="viewer"/> is in this audience.</summary>
        public bool Includes(Viewer viewer)
        {
            ArgumentNullException.ThrowIfNull(viewer);
            return Kind switch
            {
                AudienceKind.Everyone     => true,
                AudienceKind.Host         => viewer.IsHost,
                AudienceKind.Player       => !viewer.IsHost && viewer.PlayerId == PlayerId,
                AudienceKind.OtherPlayers => !viewer.IsHost && viewer.PlayerId != PlayerId,
                _                         => false,
            };
        }
    }

    /// <summary>Someone looking at the session: the host, or one player.</summary>
    public sealed record Viewer(bool IsHost, string? PlayerId)
    {
        /// <summary>The host (teacher), who sees everything.</summary>
        public static Viewer Host { get; } = new(true, null);

        /// <summary>A player, who sees only their own answers during a round.</summary>
        public static Viewer Player(string playerId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(playerId);
            return new(false, playerId);
        }
    }

    /// <summary>An event addressed to an audience, ready for the transport to deliver.</summary>
    public sealed record SessionMessage(Audience To, SessionEvent Event);

    /// <summary>
    /// The rules for who may see which event, and in what form. Shared by
    /// every transport so the classroom server and a Godot host hide the same things.
    /// </summary>
    /// <remarks>
    /// <para>
    /// During a round, a player's expression goes only to that player and the
    /// host; the other players get a <see cref="SubmissionReceived"/> saying
    /// that they submitted, so nobody can copy an answer. Everything else is public.
    /// </para>
    /// <para>
    /// Round results (<see cref="RoundEnded"/>) and final standings
    /// (<see cref="GameFinished"/>) currently go to everyone in full. The
    /// teacher's leaderboard visibility setting from the design doc will
    /// narrow these once it exists.
    /// </para>
    /// </remarks>
    public static class EventVisibility
    {
        /// <summary>Splits <paramref name="sessionEvent"/> into the messages each audience should get.</summary>
        public static IReadOnlyList<SessionMessage> Route(SessionEvent sessionEvent)
        {
            ArgumentNullException.ThrowIfNull(sessionEvent);

            return sessionEvent switch
            {
                PlayerSubmitted e =>
                [
                    new SessionMessage(Audience.Player(e.PlayerId), e),
                    new SessionMessage(Audience.Host, e),
                    new SessionMessage(Audience.OtherPlayers(e.PlayerId), new SubmissionReceived(e.PlayerId)),
                ],
                _ => [new SessionMessage(Audience.Everyone, sessionEvent)],
            };
        }

        /// <summary>Routes a list of events, keeping their order.</summary>
        public static IReadOnlyList<SessionMessage> Route(IEnumerable<SessionEvent> events)
        {
            ArgumentNullException.ThrowIfNull(events);
            return events.SelectMany(Route).ToList();
        }

        /// <summary>
        /// The form of <paramref name="sessionEvent"/> that <paramref name="viewer"/>
        /// may see, or <c>null</c> if they should not get it at all. Same rules as
        /// <see cref="Route(SessionEvent)"/>, from one viewer's side.
        /// </summary>
        public static SessionEvent? For(SessionEvent sessionEvent, Viewer viewer)
        {
            ArgumentNullException.ThrowIfNull(viewer);
            return Route(sessionEvent).FirstOrDefault(m => m.To.Includes(viewer))?.Event;
        }
    }
}
