using System.Diagnostics;
using Parallax.Adapters;
using Parallax.App;
using Parallax.Core.Operations;

namespace Parallax.Cli;

internal static partial class Program
{
    private static readonly string[] OperationHelp =
    [
        "operation generate --out <new.json> [--seed N | --stress total] [--seconds N] [--hold N] [--budget N]",
        "operation validate <scenario.json>",
        "operation cost <scenario.json>",
        "operation catalog",
        "operation run [--scenario <scenario.json>] [--until tick] [--out <new.pfop>]",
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
                ["catalog"] => OpCatalog(),
                ["generate", .. var o] => GenerateOperation(Parse(o, "--out", "--seed", "--budget", "--seconds", "--hold", "--stress")),
                ["validate" or "cost", var file] => OpCost(ReadInput(() => OpStore.LoadScenario(file))),
                ["run", .. var o] => RunOperation(Parse(o, "--scenario", "--out", "--until"), false),
                ["measure", .. var o] => RunOperation(Parse(o, "--scenario", "--out", "--until", "--stress"), true),
                ["replay", var file, "--verify", .. var o] => ReplayOperation(file, Parse(o, "--tick")),
                ["replay", var file, .. var o] => ReplayOperation(file, Parse(o, "--tick")),
                ["branch", var file, .. var o] => BranchOperation(file, Parse(o, "--out", "--tick", "--support", "--until")),
                _ => throw new ValidationError("USAGE", "Run operation --help to list commands.")
            };
        }
        catch (ArgumentException e) { throw new ValidationError("OPERATION", e.Message); }
    }

    private static object OpCatalog() => new
    {
        ruleset = "operation-v1",
        bodies = Catalog.Bodies.Select(b => new
        {
            kind = b.Kind.ToString(), domain = b.Domain.ToString(), b.Name, b.Price, b.Crew,
            b.Seats, b.Capacity, b.Speed,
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
        var original = options.ContainsKey("--stress")
            ? Formation.Stress(Number(options, "--stress", 4096))
            : Formation.Standard(Number(options, "--seed", 42));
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
        directives = game.Directives, events = game.Events.Count,
        history = game.Events.GroupBy(e => e.Kind).ToDictionary(g => g.Key, g => g.Count())
    };

    private static int EndTick(Operation game, Dictionary<string, string> options)
    {
        int maximum = game.Scenario.Seconds * 10;
        int end = Number(options, "--until", maximum);
        return end >= game.Tick && end <= maximum ? end : throw new ValidationError("USAGE", "Invalid end tick.");
    }

    private static object RunOperation(Dictionary<string, string> options, bool measure)
    {
        string? path = options.GetValueOrDefault("--out");
        if (path != null) OutputFiles.RequireUnused(path);
        if (options.ContainsKey("--stress") && options.ContainsKey("--scenario"))
            throw new ValidationError("USAGE", "Specify a scenario or a stress count.");
        var game = new Operation(options.TryGetValue("--scenario", out string? scenario)
            ? ReadInput(() => OpStore.LoadScenario(scenario))
            : options.ContainsKey("--stress") ? Formation.Stress(Number(options, "--stress", 4096))
            : Formation.Standard());
        int end = EndTick(game, options);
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
        else game.RunTo(end);

        long save = Stopwatch.GetTimestamp();
        if (path != null) OpStore.Save(path, game);
        double? saveMs = path == null ? null : Stopwatch.GetElapsedTime(save).TotalMilliseconds;
        long? bytes = path == null ? null : new FileInfo(path).Length;
        using var process = Process.GetCurrentProcess();
        long? peakWorkingSetBytes = measure ? process.PeakWorkingSet64 : null;
        return new { result = OpResult(game), timing, peakWorkingSetBytes, path, saveMs, bytes };
    }

    private static Operation ReadOperation(string path)
    {
        try { return OpStore.Load(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new ReplayError("operation", "valid operation-v1 recording", e.Message);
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
        branch.RunTo(EndTick(branch, options));
        OpStore.Save(output, branch);
        return new { parentDigest, tick, path = output, result = OpResult(branch) };
    }
}
