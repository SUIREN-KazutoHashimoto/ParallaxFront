using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Cli;

internal static partial class Program
{
    private static object Series(string[] args)
    {
        var opts = Parse(args, [.. GenerationOptions, "--runs", "--out"]);
        int runs = Number(opts, "--runs", 0);
        int seed = Number(opts, "--match-seed", 42);
        if (runs < 1 || seed + (long)runs - 1 > int.MaxValue)
            throw new ValidationError("USAGE", "Specify positive --runs and a valid range of match seeds.");
        string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Required(opts, "--out")));
        OutputFiles.RequireUnused(target);
        // Resolve the built-in profile only once. Subsequent runs use the identical pinned packs and grid.
        opts["--match-seed"] = seed.ToString(CultureInfo.InvariantCulture);
        var standard = ReadField(opts);
        var first = standard.Draft;
        string terrainHash = JsonData.Digest(JsonData.Write(first.Map));
        string regionHash = JsonData.Digest(JsonData.Write(first.Regions));
        string staging = target + ".partial-" + Guid.NewGuid().ToString("N");
        OutputFiles.RequireUnused(staging);
        Directory.CreateDirectory(staging);
        List<object> matches = [];
        for (int i = 0; i < runs; i++)
        {
            var generated = i == 0 ? first : FieldGenerator.Generate(first.Generation, first.Roster.Length / 2, seed + i);
            if (JsonData.Digest(JsonData.Write(generated.Map)) != terrainHash ||
                JsonData.Digest(JsonData.Write(generated.Regions)) != regionHash)
                throw new ValidationError("TERRAIN", "The terrain or regions changed during this series.");
            var content = standard.Edit(generated with
            {
                Map = first.Map, Regions = first.Regions, UnitCatalog = first.UnitCatalog, ScoreRule = first.ScoreRule
            });
            string recording = "run-" + (i + 1).ToString("D4", CultureInfo.InvariantCulture);
            string path = Path.Combine(staging, recording);
            var session = new FieldSession(content);
            var store = new FieldRecording(path, session);
            session.Finish();
            store.Commit();
            var replay = FieldRecording.Verify(path);
            string stateHash = JsonData.Digest(JsonData.Write(session.State));
            if (session.Id != replay.Id || stateHash != JsonData.Digest(JsonData.Write(replay.State)))
                throw new ReplayError("series", "matching final state", "different state", session.Tick);
            matches.Add(new
            {
                recording, matchId = session.Id, generated.MatchSeed, session.Result, session.State.Teams,
                stateHash, verified = true
            });
        }
        var summary = new
        {
            build = Product.Build, runs, first.Generation, terrainHash, regionHash, unitCount = first.Roster.Length,
            placementCalls = 0, phaseCalls = 0, matches
        };
        // Keep an interrupted series identifiable as partial. Never replace an existing directory.
        OutputFiles.WriteNew(Path.Combine(staging, "summary.json"), JsonData.Write(summary));
        Directory.Move(staging, target);
        return summary;
    }

    private static FieldContent AirMask(FieldContent source, int width, int depth)
    {
        var s = source.Draft;
        var map = s.Map;
        if (width < 1 || width > map.Width || depth < 1 || depth > map.Depth)
            throw new ValidationError("USAGE", "The air rectangle must fit within the terrain.");
        if (width == map.Width && depth == map.Depth) return source;
        var mask = new bool[map.Heights.Length];
        int left = (map.Width - width) / 2, top = (map.Depth - depth) / 2;
        for (int z = top; z < top + depth; z++) Array.Fill(mask, true, z * map.Width + left, width);
        // Revalidate the generated placements. Never move an excluded air unit or task for a measurement.
        return source.Edit(s with { Regions = s.Regions with { Air = [.. mask] } });
    }

    private static object Measure(string[] args)
    {
        string? configuration = typeof(Program).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;
        if (configuration != "Release")
            throw new ValidationError("BUILD", "Use a Release build for measurement.");
        var opts = Parse(args, [.. GenerationOptions, "--air-width", "--air-depth", "--record"]);
        opts.TryAdd("--match-seed", "42");
        var source = ReadField(opts);
        int airWidth = Number(opts, "--air-width", source.Draft.Map.Width);
        int airDepth = Number(opts, "--air-depth", source.Draft.Map.Depth);
        var content = AirMask(source, airWidth, airDepth);
        var scenario = content.Draft;
        string? dest = null, warmup = null;
        if (opts.TryGetValue("--record", out var folder))
        {
            dest = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            OutputFiles.RequireUnused(dest);
            warmup = dest + ".warmup-" + Guid.NewGuid().ToString("N");
            OutputFiles.RequireUnused(warmup);
        }
        var warm = SampleMatch(content, warmup);
        if (warmup != null) Directory.Delete(warmup, recursive: true);
        var trial = SampleMatch(content, dest);
        if (warm.StateTraceSha256 != trial.StateTraceSha256)
            throw new ReplayError("warmup", warm.StateTraceSha256, trial.StateTraceSha256);
        var samples = trial.TickNs.Order().ToArray();
        long recordingBytes = dest == null ? 0 :
            new DirectoryInfo(dest).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        string? cpu = OperatingSystem.IsLinux() && File.Exists("/proc/cpuinfo")
            ? File.ReadLines("/proc/cpuinfo").FirstOrDefault(x => x.StartsWith("model name", StringComparison.Ordinal))?
                .Split(':').Last().Trim()
            : Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER");
        return new
        {
            build = Product.Build, configuration, runtime = RuntimeInformation.FrameworkDescription,
            os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            cpu, logicalProcessors = Environment.ProcessorCount, gcAvailableBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            timerHz = Stopwatch.Frequency, tickHz = FieldScenario.TickHz, rendering = false, warmupMatches = 1,
            scenario.Generation, scenario.MatchSeed, scenario.Ruleset, unitCount = scenario.Roster.Length,
            taskCount = scenario.Tasks.Length, groundCells = scenario.Regions.Ground.Count(x => x),
            airWidth, airDepth, airCells = scenario.Regions.Air.Count(x => x),
            terrainHash = JsonData.Digest(JsonData.Write(scenario.Map)),
            scenarioHash = JsonData.Digest(JsonData.Write(scenario)),
            recording = dest != null, recordingBytes, trial.PeakWorkingSetBytes,
            trial.ElapsedMs, trial.SetupMs, trial.CommitMs, trial.UpdateMs, trial.TickNs,
            medianTickNs = (samples[(samples.Length - 1) / 2] + samples[samples.Length / 2]) * .5,
            p95TickNs = samples[(int)Math.Ceiling(.95 * samples.Length) - 1],
            realtimeFactor = 1000.0 * samples.Length / FieldScenario.TickHz / trial.ElapsedMs,
            states = samples.Length + 1, trial.StateTraceSha256, trial.Result
        };
    }

    private sealed record Sample(double ElapsedMs, double SetupMs, double CommitMs, double UpdateMs,
        double[] TickNs, long PeakWorkingSetBytes, string StateTraceSha256, SurveyResult Result);

    private static Sample SampleMatch(FieldContent content, string? folder)
    {
        // Retain immutable state references for validation after timing. Never hash the diagnostic trace inside a tick.
        var durations = new long[content.Draft.TimeLimitSeconds * FieldScenario.TickHz];
        var states = new SurveyState[durations.Length + 1];
        long start = Stopwatch.GetTimestamp();
        var game = new FieldSession(content);
        var store = folder == null ? null : new FieldRecording(folder, game);
        game.Play();
        game.Pause();
        states[0] = game.State;
        int count = 0;
        long ready = Stopwatch.GetTimestamp();
        while (game.Result == null)
        {
            long before = Stopwatch.GetTimestamp();
            game.SingleStep();
            durations[count] = Stopwatch.GetTimestamp() - before;
            states[++count] = game.State;
        }
        long completed = Stopwatch.GetTimestamp();
        store?.Commit(); // Includes a fresh replay validation and final directory move.
        long end = store == null ? completed : Stopwatch.GetTimestamp();
        using var process = Process.GetCurrentProcess();
        long peak = process.PeakWorkingSet64;
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int i = 0; i <= count; i++)
        {
            if (states[i].Tick != i) throw new InvalidOperationException("Skipped simulation tick.");
            digest.AppendData(JsonData.Write(states[i]));
            digest.AppendData("\n"u8);
        }
        double ms = 1000.0 / Stopwatch.Frequency;
        return new((end - start) * ms, (ready - start) * ms, (end - completed) * ms, durations.Sum() * ms,
            [.. durations.Take(count).Select(t => t * (1e9 / Stopwatch.Frequency))], peak,
            Convert.ToHexStringLower(digest.GetHashAndReset()), game.Result);
    }
}
