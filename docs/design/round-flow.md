# Round Flow & Session Rules

Design decisions for the game session engine. It is shared by the classroom
edition (Blazor) and the consumer edition (Godot/Steam).

> Status: **draft**, from the first design session (2026-12-04). Open
> questions are listed at the end.
>
> Implemented in `src/DiceMathsters.Domain/Session/` (`GameSession`,
> `SessionSettings`, snapshots and JSON) and
> `src/DiceMathsters.Application/Sessions/` (`GameSessionService` and
> commands). Not implemented yet: placement points and leaderboard
> visibility (presentation concerns).

## Engine model

- `GameSession` is a state machine: **Lobby → RoundActive → RoundReview →
  … → Finished**. It contains no networking or UI.
- **Host commands:** `Start`, `EndRound`, `NextRound`, `EndGame`, and
  `AddPlayer`/`RemovePlayer`. Calling one in the wrong state throws.
- **Player commands:** `Submit` and `MarkDone`. These never throw; problems
  come back as a `PlayerActionStatus`.
- **Time:** an `IClock` (same pattern as `IRandomProvider`). The host calls
  `Tick()` regularly so timers, grace windows and auto-advance fire; every
  command also applies anything that is due first.
- **Events:** commands queue `SessionEvent`s (`RoundStarted`,
  `PlayerSubmitted`, `TargetHit`, `RoundEnded`, `GameFinished`, …). The
  transport layer collects them with `TakeEvents()` and decides who sees
  what.
- **Players** are identified by a host-chosen id. A player who joins mid-round
  plays from the next round. Leaving keeps their results, and rejoining with
  the same id restores them.
- **No host** (e.g. Steam solo play): set `AutoAdvanceAfter` so the review
  moves on by itself.

## Application layer and persistence

- **`GameSessionService`** (Application) wraps one `GameSession` and is what a
  transport talks to. It takes **commands** (`AddPlayerCommand`,
  `StartGameCommand`, `SubmitExpressionCommand`, `TickCommand`, …) through a
  single `Handle` call and returns a `CommandResult`: accepted or rejected,
  why, the scored submission if any, and every event raised. It never
  throws for a bad command, because commands come from outside: a host
  command in the wrong state is a `Rejected` result with `InvalidState`.
  Events from timers that fell due are returned even when the command is
  rejected. Calls are serialized with a lock, and state is read through
  `Query`.
- **Who sees what** is a game rule, so it lives in the Application layer
  (`EventVisibility`), shared by every transport. `CommandResult.Messages`
  holds each event addressed to an `Audience`: `Everyone`, `Host`, one
  `Player`, or `OtherPlayers`. During a round a player's expression goes only
  to them and the host; other players get `SubmissionReceived` (who
  submitted, not what). Round results and standings currently go to everyone;
  the teacher's leaderboard visibility setting will narrow them later.
  `CommandResult.Events` is the unfiltered list, for logs.
- **Transport** owns connections: it maps audiences to SignalR connections
  or Godot peers and delivers messages. It decides nothing about content. A
  Godot host who also plays should receive only the player messages.
- **Catch-up:** `GameSessionService.GetView(viewer)` returns a `SessionView`
  of what a player (or the host) may see right now. Send it on join or
  reconnect; events keep the client current after that.
- **Authorization** (only the host may start the game, a player may only
  submit as themselves) is the transport's job, not the service's.
- **Snapshots:** `GameSession.ToSnapshot()` captures the whole session
  (settings, players, finished rounds, the round in progress with every
  submission, timers, pending events) as a `GameSessionSnapshot`, and
  `GameSession.Restore` rebuilds it. Timers are absolute times, so a round
  that should have ended while stored ends on the first command or tick
  after restoring. The random generator's state is not stored; restored
  sessions roll new rounds with the provider they are given. Snapshots carry
  a format `Version`, and restoring checks that the snapshot is consistent.
  A snapshot holds every player's answers, so it stays on the server (saving,
  crash recovery, handing over to another host) and is never sent to clients.
- **JSON:** `SessionJson` (Domain) reads and writes snapshots, events and
  commands with `System.Text.Json`: camelCase names, enums as names, and a
  `"type"` discriminator on events and commands. Clients use the same
  options, so both sides agree on the shape. Invalid data (a d6 showing 9,
  a missing field) is reported as a `JsonException`.

## Round lifecycle

1. **Setup:** the server rolls the dice and picks a target from the session's
   difficulty profile, validation rules and allowed operations (`RoundSetup`).
2. **Play:** players build expressions and submit them
   (`SubmitExpressionHandler`).
3. **End:** the round closes when any of the mode's end conditions is met.
4. **Review:** results are shown, then the next round starts or the game ends.

## Configurable rules

Everything below is a **session setting**. Game modes are named presets over
these settings, the same pattern as `ValidationRules` and `DifficultyProfile`.

### Submissions per round
- **One, locked in:** a single submission.
- **Unlimited, best counts:** the submission with the highest *total* (round
  score + speed bonus) counts.
- **Unlimited, last counts:** each submission replaces the previous one.

**"I'm done" button:** some modes offer it. It locks in the player's
best/last answer and counts toward the "everyone has submitted" end
condition. Without it, a mode that allows resubmits can never end on
"everyone has submitted".

### Round end conditions (any combination)
- **Timer:** the round has a countdown.
- **Everyone has submitted:** every player has locked in, or pressed "I'm done".
- **Target hit (Blitz only):** the first exact answer ends the round, after a
  **configurable grace window** (a few seconds by default; 0 means strictly
  first wins). Every exact answer received within the window ties.
- **Teacher/host ends round:** always available as a manual control, whatever
  the mode.

### Game length
Configurable: a fixed number of rounds, a fixed total time, or open-ended
(the teacher/host stops the game).

## Scoring

- **Round score:** the existing 1–100 EaseOutSine curve (`RoundScorer`).
  Invalid submissions score 0.
- **Game total:** the sum of round scores.
- **Speed bonus (optional, timed rounds only):**
  - Accuracy-gated with a **cliff**: only a submission whose round score is at
    or above a threshold earns a bonus. This stops rapid-fire guessing from
    making up for accuracy.
  - The bonus amount **diminishes with the time remaining** in the round. A
    UI may show it as a draining "bonus" indicator. The engine exposes the
    current bonus value so clients can draw it.
- **Placement points:** available as an option, aimed mainly at the Steam
  edition. In the classroom, rank labels like "1st place" carry competitive
  weight, so the classroom leaderboard should favour point gaps over ranks.
- **No answer:** if a round ends and a player never submitted, that round
  **does not count** toward their total or averages. It is still recorded
  as "no answer" for metrics.

## Client pre-check
The expression builder checks an expression **before** it can be submitted:
dice usage, allowed operations, syntax, and invalid math (division by zero,
non-real results). Submit stays disabled until the expression passes, and the
player gets instant feedback on what is wrong. As a result, invalid
submissions should be rare, and the 0 they score does not unfairly drag down
averages.

- Clients run the **same Domain checks** as the server, reused rather than
  reimplemented, so client and server cannot disagree. Godot references
  Domain directly; the Blazor client uses it either on the server (Blazor
  Server) or in the browser (WebAssembly).
- The server **still validates every submission**, because clients are
  untrusted. Anything invalid that gets through scores 0 as usual.
- Pre-checking does not reveal anything secret: the dice and target are
  already known to clients.

## Leaderboard visibility (classroom)
The teacher chooses: full rankings, top few, points gap to the leader, own
score only, or hidden.

## Example mode presets

| Mode | Submissions | "I'm done" | Ends when | Speed bonus |
|---|---|---|---|---|
| **Blitz** | Unlimited, best counts | No | Timer, or target hit + grace window | Yes |
| **Self-paced** | One, locked in | n/a | Everyone has submitted (optional timer) | No |
| **Classic** | Configurable | Optional | Timer | Optional |

(The teacher/host can end a round in every mode.)

## Open questions
- **Speed bonus numbers:** the accuracy threshold (e.g. a score of 90+), the
  maximum bonus, and the decay curve (linear vs. stepped).
- **Defaults:** round duration, number of rounds, and grace window length.
- **Joining:** late joiners, and players who disconnect mid-round.
- **Steam edition:** solo play and local multiplayer specifics, and which
  presets to ship.
