using System.Diagnostics;
using System.Globalization;
using Parallax.Adapters.Planning;
using Parallax.Adapters;
using Parallax.App;
using Parallax.Core.Operations;

namespace Parallax.Cli;

internal static partial class Program
{
    private static readonly string[] OperationHelp =
    [
        "Default ruleset operation-v3. Economy amounts are milli-points, upkeep rates in milli-points per second and lastReport in ticks.",
        "operation generate --out <new.json> [--ruleset operation-v1|operation-v2|operation-v3] [--seed N | --stress total] [--seconds N] [--hold N] [--budget N]",
        "operation validate <scenario.json>",
        "operation cost <scenario.json>",
        "operation catalog [--ruleset operation-v1|operation-v2|operation-v3]",
        "operation run [--scenario <scenario.json> | --ruleset operation-v1|operation-v2|operation-v3] [--until tick] [--out <new.pfop>]",
        "operation run (v2 and v3) [--place-a ollama|openai] [--place-b ollama|openai] [--phase-a ollama|openai] [--phase-b ollama|openai] [--phase-seconds 30,90]",
        "Ollama models [--model-a NAME] [--model-b NAME]. OpenAI models [--openai-model-a NAME] [--openai-model-b NAME] (default gpt-4.1-mini).",
        "Limits [--port 11434] [--timeout 60] [--max-calls 12] [--max-output-tokens 8192]. OpenAI routes use the player's API account and can incur charges.",
        "operation replay <match.pfop> [--verify] [--tick N]",
        "operation branch <match.pfop> --tick N [--support 0|1] [--until tick] --out <new.pfop>",
        "operation measure [--scenario <scenario.json> | --stress total] [--until tick] [--out <new.pfop>]"
    ];

    private static object Operations(string[] args)
    {
        try
        {
            return args switch
            {
                [] or ["help"] or ["--help"] => OperationHelp,
                ["catalog", .. var o] => OpCatalog(Ruleset(Parse(o, "--ruleset"))),
                ["generate", .. var o] => GenerateOperation(Parse(o, "--out", "--seed", "--budget", "--seconds", "--hold", "--stress", "--ruleset")),
                ["validate" or "cost", var file] => OpCost(ReadInput(() => OpStore.LoadScenario(file))),
                ["run", .. var o] => RunOperation(Parse(o, ["--scenario", "--out", "--until", "--ruleset", "--phase-seconds", .. PlannerFlags]), false),
                ["measure", .. var o] => RunOperation(Parse(o, "--scenario", "--out", "--until", "--stress", "--ruleset"), true),
                ["replay", var file, "--verify", .. var o] => ReplayOperation(file, Parse(o, "--tick")),
                ["replay", var file, .. var o] => ReplayOperation(file, Parse(o, "--tick")),
                ["branch", var file, .. var o] => BranchOperation(file, Parse(o, "--out", "--tick", "--support", "--until")),
                _ => throw new ValidationError("USAGE", "Run operation --help to list commands.")
            };
        }
        catch (ArgumentException e) { throw new ValidationError("OPERATION", e.Message); }
    }

    private static string Ruleset(Dictionary<string, string> options) =>
        options.GetValueOrDefault("--ruleset") switch
        {
            null or "operation-v3" => "operation-v3",
            "operation-v2" => "operation-v2",
            "operation-v1" => "operation-v1",
            _ => throw new ValidationError("USAGE", "Unknown operation ruleset.")
        };

    private static Scenario InitialFormation(Dictionary<string, string> options)
    {
        if (options.TryGetValue("--scenario", out var path))
        {
            if (options.ContainsKey("--stress") || options.ContainsKey("--ruleset"))
                throw new ValidationError("USAGE", "A scenario file already specifies its formation and ruleset.");
            return ReadInput(() => OpStore.LoadScenario(path));
        }
        string ruleset = Ruleset(options);
        if (options.ContainsKey("--stress"))
        {
            int count = Number(options, "--stress", 4096);
            return ruleset switch
            {
                "operation-v1" => Formation.Stress(count),
                "operation-v2" => Formation.StressV2(count),
                _ => Formation.StressV3(count)
            };
        }
        int seed = Number(options, "--seed", 42);
        return ruleset switch
        {
            "operation-v1" => Formation.Standard(seed),
            "operation-v2" => Formation.StandardV2(seed),
            _ => Formation.StandardV3(seed)
        };
    }

    private static object OpCatalog(string ruleset) => new
    {
        ruleset,
        bodies = Catalog.Bodies.Select(b => new
        {
            kind = b.Kind.ToString(), domain = b.Domain.ToString(), b.Name, b.Price, b.Crew,
            b.Seats, b.Capacity, speed = ruleset == "operation-v3" ? Movement.TopSpeed(b.Kind) : b.Speed,
            gear = Catalog.Default(b.Kind), families = Catalog.Families(b.Kind),
            roots = Catalog.Choices(b.Kind),
            children = Catalog.Families(b.Kind)
                .ToDictionary(family => family, family => Catalog.Choices(b.Kind, family + "-1"))
                .Where(pair => pair.Value.Length > 0).ToDictionary()
        }),
        stackable = Catalog.Parts.Select(p => p.Family).Distinct().Where(Catalog.Stackable),
        parts = Catalog.Parts
    };

    private static object OpCost(Scenario scenario) => new
    {
        valid = true, scenario.Ruleset, scenario.Seed, scenario.Budget, scenario.Seconds, scenario.HoldSeconds,
        units = scenario.Roster.Length,
        teams = Enumerable.Range(0, 2).Select(team =>
        {
            int cost = Formation.Cost(scenario, team);
            var roster = scenario.Roster.Where(r => r.Team == team).ToArray();
            return new
            {
                team, units = roster.Length, cost, remaining = scenario.Budget - cost,
                people = roster.Sum(r => Catalog.Bodies[(int)r.Kind].Crew),
                upkeep = scenario.Ruleset == "operation-v3" ? new
                {
                    scouts = roster.Count(Formation.IsScout),
                    baseRate = roster.Sum(r => Operation.Upkeep(r, atBase: true)),
                    deployedRate = roster.Sum(r => Operation.Upkeep(r, atBase: false))
                } : null,
                breakdown = roster.GroupBy(r => r.Kind).OrderBy(g => g.Key).Select(g => new
                {
                    kind = g.Key.ToString(), count = g.Count(), cost = g.Sum(r => Catalog.Evaluate(r.Kind, r.Gear).Cost)
                })
            };
        })
    };

    private static object GenerateOperation(Dictionary<string, string> options)
    {
        string path = Required(options, "--out");
        if (options.ContainsKey("--seed") && options.ContainsKey("--stress"))
            throw new ValidationError("USAGE", "Stress formations have a fixed seed.");
        var original = InitialFormation(options);
        var scenario = original with
        {
            Seconds = Number(options, "--seconds", original.Seconds),
            HoldSeconds = Number(options, "--hold", original.HoldSeconds),
            Budget = Number(options, "--budget", original.Budget)
        };
        OpStore.SaveScenario(path, scenario);
        return new { path, formation = OpCost(scenario) };
    }

    private static object OpResult(Operation game) => new
    {
        game.Scenario.Ruleset, game.Tick, phase = game.Phase.ToString(), game.Winner, game.Home, game.Alive,
        game.Hold, units = game.Units.Length, digest = game.Digest(), checkpoints = game.Hashes.Count,
        directives = game.Directives, plans = game.Plans.Where(p => p.Tick <= game.Tick), events = game.Events.Count,
        history = game.Events.GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Count()),
        objectEvents = game.ObjectEvents.Count,
        objectHistory = game.ObjectEvents.GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Count()),
        economy = game.Scenario.Ruleset == "operation-v3" ? new[] { game.Costs(0), game.Costs(1) } : []
    };

    private static int EndTick(Scenario scenario, Dictionary<string, string> options, int minimum = 0)
    {
        int maximum = scenario.Seconds * 10;
        int end = Number(options, "--until", maximum);
        return end >= minimum && end <= maximum ? end : throw new ValidationError("USAGE", "Invalid end tick.");
    }

    private static OperationPlanner? MatchPlanner(Dictionary<string, string> options)
    {
        if (!PlannerFlags.Any(options.ContainsKey) && !options.ContainsKey("--phase-seconds")) return null;
        var args = PlannerArguments(options);
        var seconds = new List<int>();
        if (options.TryGetValue("--phase-seconds", out var times))
        {
            foreach (string value in times.Split(','))
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int at))
                    throw new ValidationError("USAGE", "Specify whole seconds separated by commas.");
                seconds.Add(at);
            }
        }
        if (args.Routes.Any(r => r.Purpose == "phase") != (seconds.Count > 0))
            throw new ValidationError("USAGE", "Specify --phase-seconds together with --phase-a or --phase-b.");
        return new OperationPlanner(args.Routes, seconds, args.MaxCalls, args.MaxOutputTokens);
    }

    private static object RunOperation(Dictionary<string, string> options, bool measure)
    {
        string? path = options.GetValueOrDefault("--out");
        if (path != null) OutputFiles.RequireUnused(path);
        var initial = InitialFormation(options);
        int end = EndTick(initial, options);
        using var planner = MatchPlanner(options);
        var game = planner == null ? new Operation(initial) : planner.StartAsync(initial).GetAwaiter().GetResult();
        object? timing = null;
        if (measure)
        {
            if (end == 0) throw new ValidationError("USAGE", "Measure requires at least one tick.");
            var steps = new double[end];
            long start = Stopwatch.GetTimestamp();
            while (game.Tick < end && game.Winner < 0)
            {
                long before = Stopwatch.GetTimestamp();
                game.Step();
                steps[game.Tick - 1] = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
            }
            var elapsed = Stopwatch.GetElapsedTime(start);
            Array.Sort(steps, 0, game.Tick);
            timing = new
            {
                simulationMs = elapsed.TotalMilliseconds,
                realtime = game.Tick / 10.0 / elapsed.TotalSeconds,
                medianMs = steps[(game.Tick - 1) / 2],
                p95Ms = steps[(game.Tick * 95 - 1) / 100],
                maximumMs = steps[game.Tick - 1]
            };
        }
        else if (planner == null) game.RunTo(end);
        else
        {
            while (game.Tick < end && game.Winner < 0)
            {
                game.RunTo(planner.Clip(game, end));
                if (planner.Due(game)) planner.DecideAsync(game).GetAwaiter().GetResult();
            }
        }

        long save = Stopwatch.GetTimestamp();
        if (path != null) OpStore.Save(path, game);
        double? saveMs = path == null ? null : Stopwatch.GetElapsedTime(save).TotalMilliseconds;
        long? bytes = path == null ? null : new FileInfo(path).Length;
        using var process = Process.GetCurrentProcess();
        long? peakWorkingSetBytes = measure ? process.PeakWorkingSet64 : null;
        return new { result = OpResult(game), calls = planner?.Calls ?? 0, usage = planner?.Usage ?? [],
            timing, peakWorkingSetBytes, path, saveMs, bytes };
    }

    private static Operation ReadOperation(string path)
    {
        try { return OpStore.Load(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new ReplayError("operation", "valid operation-v1, operation-v2 or operation-v3 recording", e.Message);
        }
    }

    private static object ReplayOperation(string path, Dictionary<string, string> options)
    {
        long start = Stopwatch.GetTimestamp();
        var game = ReadOperation(path);
        double verifyMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        int recordedTick = game.Tick;
        int tick = Number(options, "--tick", recordedTick);
        if (tick > recordedTick) throw new ValidationError("USAGE", "Tick outside recording.");
        start = Stopwatch.GetTimestamp();
        if (tick < recordedTick) game.Seek(tick);
        return new { verified = true, recordedTick, verifyMs,
            seekMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds, result = OpResult(game) };
    }

    private static object BranchOperation(string path, Dictionary<string, string> options)
    {
        string output = Required(options, "--out");
        OutputFiles.RequireUnused(output);
        int tick = Number(options, "--tick", -1);
        if (tick < 0) throw new ValidationError("USAGE", "Specify --tick.");
        var parent = ReadOperation(path);
        string parentDigest = parent.Digest();
        if (tick > parent.Tick) throw new ValidationError("USAGE", "Tick outside recording.");
        if (tick != parent.Tick) parent.Seek(tick);
        var branch = parent.Fork();
        if (options.ContainsKey("--support"))
        {
            int team = Number(options, "--support", -1);
            if (team is not (0 or 1) || branch.Winner >= 0)
                throw new ValidationError("USAGE", "Expected a live match and team 0 or 1.");
            branch.SetPolicy(team, true);
        }
        branch.RunTo(EndTick(branch.Scenario, options, branch.Tick));
        OpStore.Save(output, branch);
        return new { parentDigest, tick, path = output, result = OpResult(branch) };
    }
}
