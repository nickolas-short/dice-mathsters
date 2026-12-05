using DiceMathsters.Application.Handlers;
using DiceMathsters.Domain.Game;
using DiceMathsters.Domain.Random;
using DiceMathsters.Domain.Session;
using DiceMathsters.Domain.Time;

// Informal scratchpad for manual exploration. Not part of the production system.
namespace DiceMathsters.Testbench
{
    internal class Program
    {
        static void Main()
        {
            var random = new SystemRandomProvider();

            Section("Expression Evaluator");
            {
                string expr = "-(3 * (4 + 2))";
                double result = EvaluateExpressionHandler.Evaluate(expr);
                Console.WriteLine($"  '{expr}' = {result}");
            }

            Section("Dice Roll + Server Round-Trip");
            {
                var set = DiceSetHandler.RollStandard(random);

                Console.WriteLine("  Rolled:");
                foreach (var roll in set.Rolls)
                    Console.WriteLine($"    {roll.DiceType,-5} : {roll.Value}");

                var message      = set.Rolls.Select(r => (r.DiceType, r.Value)).ToArray();
                var reconstructed = DiceSetHandler.FromServerMessage(message);
                Console.WriteLine($"\n  Round-trip match: {set.Values.SequenceEqual(reconstructed.Values)}");
            }

            Section("Target Number Generation");
            {
                var set = DiceSetHandler.RollStandard(random);

                Console.WriteLine("  Dice values: " + string.Join(", ", set.Values));
                Console.WriteLine();

                foreach (var (label, profile) in new[]
                {
                    ("Easy",     DifficultyProfile.Easy),
                    ("Standard", DifficultyProfile.Standard),
                    ("Advanced", DifficultyProfile.Advanced),
                    ("Expert",   DifficultyProfile.Expert),
                })
                {
                    int target = TargetNumberGenerator.Generate(set, profile, random);
                    Console.WriteLine($"  {label,-10} : target {target}");
                }
            }

            Section("Expression Validation");
            {
                var set = DiceSetHandler.RollStandard(random);

                Console.WriteLine("  Dice values: " + string.Join(", ", set.Values));
                Console.WriteLine();

                // Build a valid expression using all dice values joined by +
                string validExpr   = string.Join(" + ", set.Values);
                // Repeat the first value to force a violation
                string invalidExpr = string.Join(" + ", set.Values) + $" + {set.Values[0]}";
                // Omit the last die
                string subsetExpr  = string.Join(" + ", set.Values.Take(set.Values.Count - 1));

                PrintValidation("All dice, Strict",          validExpr,   set, ValidationRules.Strict);
                PrintValidation("Repeated die, Strict",      invalidExpr, set, ValidationRules.Strict);
                PrintValidation("Subset, Strict",            subsetExpr,  set, ValidationRules.Strict);
                PrintValidation("Subset, SubsetAllowed",     subsetExpr,  set, ValidationRules.SubsetAllowed);
                PrintValidation("Repeated die, DoubleUse",   invalidExpr, set, ValidationRules.DoubleUse);
                PrintValidation("Unparseable expression",    "4 @ 2",     set, ValidationRules.Strict);
            }

            Section("Round Scoring");
            {
                var set    = DiceSetHandler.RollStandard(random);
                int target = TargetNumberGenerator.Generate(set, DifficultyProfile.Standard, random);

                Console.WriteLine($"  Dice values: {string.Join(", ", set.Values)}");
                Console.WriteLine($"  Target:      {target}");
                Console.WriteLine();

                // Build a few expressions with varying accuracy
                var candidates = new[]
                {
                    ("Perfect match",    (double)target),
                    ("Off by 1",         (double)(target + 1)),
                    ("Off by 2",         (double)(target - 2)),
                    ("Off by 10%",       target * 1.10),
                    ("Off by 25%",       target * 1.25),
                    ("Off by 50%",       target * 1.50),
                    ("Off by 100%",      target * 2.00),
                    ("Way off (×5)",     target * 5.00),
                };

                foreach (var (label, result) in candidates)
                {
                    int score = RoundScorer.ScoreSubmission(target, result);
                    Console.WriteLine($"  {label,-20} result={result,8:F1}  score={score,3}");
                }

                Console.WriteLine();

                // Now validate + score a real expression built from the dice
                string expr       = string.Join(" + ", set.Values);
                double exprResult = EvaluateExpressionHandler.Evaluate(expr);
                var validation    = ExpressionValidator.Validate(expr, set, ValidationRules.Strict);
                int exprScore     = validation.IsValid
                    ? RoundScorer.ScoreSubmission(target, exprResult)
                    : RoundScorer.InvalidScore;

                Console.WriteLine($"  Expression:  '{expr}'");
                Console.WriteLine($"  Result:      {exprResult}");
                Console.WriteLine($"  Valid:       {validation.IsValid}");
                Console.WriteLine($"  Score:       {exprScore}");
            }

            Section("Submission Pipeline");
            {
                var round = RoundSetupHandler.Setup(
                    DifficultyProfile.Standard,
                    ValidationRules.SubsetAllowed,
                    AllowedOperations.Standard,
                    random);

                var v = round.Dice.Values;
                Console.WriteLine($"  Dice values: {string.Join(", ", v)}");
                Console.WriteLine($"  Target:      {round.Target}");
                Console.WriteLine($"  Operations:  Standard (no exponentiation), dice subset allowed");
                Console.WriteLine();

                var submissions = new[]
                {
                    string.Join(" + ", v),
                    $"{v[0]} * {v[1]} + {v[2]}",
                    $"{v[4]} * -{v[0]}",
                    $"{v[1]} ^ {v[0]}",
                    $"{v[5]} / ({v[0]} - {v[0]})",
                    $"{v[0]} +",
                    "99",
                };

                foreach (var expr in submissions)
                {
                    var result = SubmitExpressionHandler.Submit(expr, round);
                    Console.WriteLine($"  '{expr}'");
                    Console.WriteLine($"    {result}");
                }
            }

            Section("Game Session (scripted Blitz game)");
            {
                // Fixed dice (2, 3, 4, 5, 6, 10) and target 9 every round, and a
                // manual clock, so the script plays out the same way every run.
                var clock    = new ManualClock();
                var settings = SessionSettings.Blitz with
                {
                    DiceRules = ValidationRules.SubsetAllowed,
                    Length    = GameLength.Rounds(2),
                };
                var session = new GameSession(settings, new FixedRandomProvider(2, 3, 4, 5, 6, 10, 9), clock);
                var start   = clock.UtcNow;

                // Advance the clock to a point in the game, apply timers, and
                // print whatever events came out, the way a transport layer would.
                void At(int seconds, string action, Action command)
                {
                    clock.Advance(start.AddSeconds(seconds) - clock.UtcNow);
                    session.Tick();
                    Console.WriteLine($"  [{seconds,3}s] {action}");
                    command();
                    PrintEvents(session, start);
                }

                At(0,   "Ann and Bob join",            () => { session.AddPlayer("ann", "Ann"); session.AddPlayer("bob", "Bob"); });
                At(0,   "Host starts the game",        session.Start);
                At(5,   "Ann submits 4+6 (near miss)", () => session.Submit("ann", "4+6"));
                At(8,   "Bob submits 4 @ 5 (typo)",    () => session.Submit("bob", "4 @ 5"));
                At(12,  "Ann submits 4+5 (exact!)",    () => session.Submit("ann", "4+5"));
                At(14,  "Bob submits 4+5 in grace",    () => session.Submit("bob", "4+5"));
                At(15,  "Tick: grace window closes",   session.Tick);
                At(20,  "Host starts round 2",         session.NextRound);
                At(30,  "Ann submits 2+3",             () => session.Submit("ann", "2+3"));
                At(80,  "Tick: round 2 timer expires", session.Tick);
                At(85,  "Host advances",               session.NextRound);

                // Not possible from outside Domain, because SessionEvent's
                // constructor is internal:
                //   record MyEvent : SessionEvent;   // error CS0122
            }
        }

        static void PrintEvents(GameSession session, DateTimeOffset start)
        {
            string T(DateTimeOffset? t) => t is { } v ? $"{(v - start).TotalSeconds:0}s" : "none";

            foreach (var e in session.TakeEvents())
            {
                // Pattern matching on the concrete event type, as a transport layer would.
                string text = e switch
                {
                    PlayerJoined j    => $"PlayerJoined     {j.Name}",
                    PlayerLeft l      => $"PlayerLeft       {l.PlayerId}",
                    RoundStarted r    => $"RoundStarted     round {r.RoundNumber}, dice [{string.Join(", ", r.Setup.Dice.Values)}], target {r.Setup.Target}, ends at {T(r.EndsAt)}",
                    PlayerSubmitted s => $"PlayerSubmitted  {s.PlayerId}: '{s.Submission.Result.Expression}' -> " +
                                         (s.Submission.Result.IsValid
                                             ? $"{s.Submission.Result.Value}, score {s.Submission.Result.Score} + bonus {s.Submission.SpeedBonus} = {s.Submission.Total}"
                                             : $"invalid ({s.Submission.Result.Failure})"),
                    PlayerFinished f  => $"PlayerFinished   {f.PlayerId}",
                    TargetHit h       => $"TargetHit        {h.PlayerId}; round now ends at {T(h.RoundEndsAt)}",
                    RoundEnded re     => $"RoundEnded       round {re.Result.RoundNumber} ({re.Result.EndReason}), final: {re.IsFinalRound}; " +
                                         string.Join(", ", re.Result.Players.Select(p =>
                                             p.Counts ? $"{p.PlayerId} {p.Total}" : $"{p.PlayerId} no answer (doesn't count)")),
                    GameFinished g    => "GameFinished     standings: " +
                                         string.Join(", ", g.Standings.Select(s =>
                                             $"{s.Name} {s.TotalPoints} pts over {s.RoundsCounted} round(s), avg {s.AverageScore:0.#}")),
                    _                 => e.ToString(),
                };
                Console.WriteLine($"           -> {text}");
            }
        }

        // ----------------------------------------------------------------
        //  Helpers
        // ----------------------------------------------------------------

        static void Section(string title)
        {
            Console.WriteLine();
            Console.WriteLine($"── {title} {'─'.Repeat(Math.Max(0, 50 - title.Length))}");
        }

        static void PrintValidation(string label, string expr, DiceMathsters.Domain.Dice.DiceSet set, ValidationRules rules)
        {
            var result = ExpressionValidator.Validate(expr, set, rules);
            string status = result.IsValid ? "✓ Valid" : $"✗ {result.FailureReason}";
            Console.WriteLine($"  [{label}]");
            Console.WriteLine($"    '{expr}'");
            Console.WriteLine($"    {status}");
            Console.WriteLine();
        }
    }

    internal static class CharExtensions
    {
        internal static string Repeat(this char c, int count) => new(c, count);
    }
}
