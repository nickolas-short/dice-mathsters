using System.Text.Json.Serialization;

namespace DiceMathsters.Application.Sessions
{
    /// <summary>
    /// A request to change a game session, handled by <see cref="GameSessionService.Handle"/>.
    /// </summary>
    /// <remarks>
    /// Commands are plain data, so a transport can receive them as JSON
    /// (with <see cref="Domain.Session.SessionJson.Options"/>) and pass them
    /// straight in. Each carries a <c>"type"</c> discriminator. Deciding
    /// <em>who</em> may send which command (only the host may start the game,
    /// a player may only submit as themselves) is the transport's job.
    /// </remarks>
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
    [JsonDerivedType(typeof(AddPlayerCommand),        "addPlayer")]
    [JsonDerivedType(typeof(RemovePlayerCommand),     "removePlayer")]
    [JsonDerivedType(typeof(StartGameCommand),        "startGame")]
    [JsonDerivedType(typeof(EndRoundCommand),         "endRound")]
    [JsonDerivedType(typeof(NextRoundCommand),        "nextRound")]
    [JsonDerivedType(typeof(EndGameCommand),          "endGame")]
    [JsonDerivedType(typeof(TickCommand),             "tick")]
    [JsonDerivedType(typeof(SubmitExpressionCommand), "submitExpression")]
    [JsonDerivedType(typeof(MarkDoneCommand),         "markDone")]
    public abstract record SessionCommand;

    // ---- Host commands ----

    /// <summary>Adds a player, or brings back one who left.</summary>
    public sealed record AddPlayerCommand(string PlayerId, string Name) : SessionCommand;

    /// <summary>Marks a player as having left; their results are kept.</summary>
    public sealed record RemovePlayerCommand(string PlayerId) : SessionCommand;

    /// <summary>Starts the game and its first round.</summary>
    public sealed record StartGameCommand : SessionCommand;

    /// <summary>Ends the active round now.</summary>
    public sealed record EndRoundCommand : SessionCommand;

    /// <summary>Moves from the round review to the next round (or the end of the game).</summary>
    public sealed record NextRoundCommand : SessionCommand;

    /// <summary>Ends the game now.</summary>
    public sealed record EndGameCommand : SessionCommand;

    /// <summary>Applies timers, grace windows and auto-advance that are due.</summary>
    public sealed record TickCommand : SessionCommand;

    // ---- Player commands ----

    /// <summary>A player submits an expression for the active round.</summary>
    public sealed record SubmitExpressionCommand(string PlayerId, string Expression) : SessionCommand;

    /// <summary>A player presses "I'm done".</summary>
    public sealed record MarkDoneCommand(string PlayerId) : SessionCommand;
}
