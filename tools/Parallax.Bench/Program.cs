using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Parallax.Adapters;
using Parallax.App;
using Parallax.Core;

// Run from the repository root. Only the final JSON report goes to stdout.
const int Warmups = 5, Runs = 7;
string[] profiles = ["boundary", "late-bell"];
try
{
    var config = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
    if (config != "Release") throw new InvalidOperationException();
    if (args is [var profile, "record" or "memory"] && profiles.Contains(profile))
    {
        Console.WriteLine(JsonSerializer.Serialize(Measure(profile, args[1] == "record"), JsonSerializerOptions.Web));
        return 0;
    }
    if (args.Length != 0) throw new ArgumentException();
    var cases = profiles.SelectMany(name => new[] { Worker(name, "memory"), Worker(name, "record") }).ToArray();
    var report = new
    {
        Product.Build, config, runtime = RuntimeInformation.FrameworkDescription,
        os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.ProcessArchitecture.ToString(),
        cpu = OperatingSystem.IsLinux() ? File.ReadLines("/proc/cpuinfo")
            .FirstOrDefault(x => x.StartsWith("model name", StringComparison.Ordinal))?.Split(':').Last().Trim() : null,
        logicalProcessors = Environment.ProcessorCount,
        gcAvailableBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
        rendering = false, warmupMatchesPerCase = Warmups, measuredMatchesPerCase = Runs,
        timerHz = Stopwatch.Frequency,
        method = new
        {
            tick = "One MatchSession.Advance at 1x. Per-case median and nearest-rank p95 pool all measured ticks.",
            elapsed = "Session creation through finish, including ReplayStore creation and verified commit when recording. Excludes pack resolution, file sizing and cleanup.",
            realtimeFactor = "Simulated duration divided by median elapsed duration. No real-time waits.",
            memory = "Peak process working set per isolated case, including runtime, warmup and in-memory frames.",
            recordingBytes = "Sum of file lengths in one completed replay, including frozen packs."
        },
        cases
    };
    Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine($"Benchmark failed ({e.GetType().Name}). Run the Release build from the repository root.");
    return 1;
}

// Isolate memory high-water marks so later cases do not inherit earlier peaks.
static JsonElement Worker(string profile, string mode)
{
    var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, UseShellExecute = false };
    if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
    start.ArgumentList.Add(profile);
    start.ArgumentList.Add(mode);
    using var worker = Process.Start(start)!;
    string json = worker.StandardOutput.ReadToEnd();
    worker.WaitForExit();
    if (worker.ExitCode != 0) throw new InvalidOperationException();
    return JsonSerializer.Deserialize<JsonElement>(json);
}

static object Measure(string profile, bool recording)
{
    var content = new PackResolver("handoff/mods").Resolve(PackResolver.LoadProfile($"handoff/profiles/{profile}.json"));
    var draft = content.Draft;
    var scratch = Path.Combine(AppContext.BaseDirectory, $"bench-{Guid.NewGuid():N}");
    OutputFiles.RequireUnused(scratch);
    Directory.CreateDirectory(scratch);
    try
    {
        for (int i = 0; i < Warmups; i++) Run(content, recording, scratch);
        var samples = Enumerable.Range(0, Runs).Select(_ => Run(content, recording, scratch)).ToArray();
        using var process = Process.GetCurrentProcess();
        long peakWorkingSetBytes = process.PeakWorkingSet64;
        var result = samples.Select(s => s.Result).Distinct().Single();
        var recordingBytes = samples.Select(s => s.Bytes).Distinct().Single();
        var ticks = samples.SelectMany(s => s.Durations).Order().ToArray();
        var elapsed = samples.Select(s => s.Elapsed).ToArray();
        double medianSeconds = elapsed.Order().ElementAt(Runs / 2) / (double)Stopwatch.Frequency;
        double tickMedian = (ticks[(ticks.Length - 1) / 2] + ticks[ticks.Length / 2]) / 2.0;
        double nanoseconds = 1e9 / Stopwatch.Frequency;
        return new
        {
            profile, recording, draft.Ruleset, draft.TickHz, draft.Map, unitCount = draft.Units.Length, result,
            measuredTicks = ticks.Length, medianTickNs = Math.Round(tickMedian * nanoseconds, 2),
            p95TickNs = Math.Round(ticks[(int)Math.Ceiling(ticks.Length * 0.95) - 1] * nanoseconds, 2),
            elapsedMs = elapsed.Select(t => Math.Round(t * 1000.0 / Stopwatch.Frequency, 6)).ToArray(),
            medianElapsedMs = Math.Round(medianSeconds * 1000, 6),
            realtimeFactor = Math.Round(result.Tick / (double)draft.TickHz / medianSeconds, 2),
            peakWorkingSetBytes, recordingBytes
        };
    }
    finally { Directory.Delete(scratch, recursive: true); }
}

static Sample Run(MatchContent content, bool recording, string scratch)
{
    var durations = new long[content.Draft.TimeLimitSeconds * MarkerBoard.TickHz];
    var interval = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / MarkerBoard.TickHz);
    var path = Path.Combine(scratch, Guid.NewGuid().ToString("N"));
    long start = Stopwatch.GetTimestamp();
    var match = new MatchSession(content);
    var store = recording ? new ReplayStore(path, match) : null;
    match.Play();
    int count = 0;
    while (match.Status == Progress.Running)
    {
        long before = Stopwatch.GetTimestamp();
        match.Advance(interval);
        durations[count++] = Stopwatch.GetTimestamp() - before;
    }
    store?.Commit();
    long elapsed = Stopwatch.GetTimestamp() - start;
    if (match.Result is null || count != match.Tick) throw new InvalidOperationException();
    long bytes = recording ? new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0;
    return new Sample(match.Result, elapsed, durations[..count], bytes);
}

internal sealed record Sample(Outcome Result, long Elapsed, long[] Durations, long Bytes);
