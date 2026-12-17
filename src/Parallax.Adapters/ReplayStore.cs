using System.Collections.Immutable;
using System.Text;
using Parallax.App;
using Parallax.Core;
using static Parallax.Adapters.BoundedFiles;

namespace Parallax.Adapters;

public sealed class ReplayError(string target, string expected, string actual, long? tick = null)
    : Exception($"Replay mismatch: {target}" + (tick is null ? "" : $" at tick {tick}"))
{
    public string Target { get; } = target;
    public string Expected { get; } = expected;
    public string Actual { get; } = actual;
    public long? Tick { get; } = tick;
}

public static class Product
{
    public const string Build = "pf-0.7.0-p9.1";
    public const string PlannerBuild = "pf-0.6.0-p8.1";
    public const string OperationBuild = "pf-0.5.0-p7.1";
    public const string ArenaBuild = "pf-0.4.0-p6.1";
    public const string ExerciseBuild = "pf-0.3.0-p5.1";
    public const string AnalysisBuild = "pf-0.2.0-p4.1";
    public const string PhaseBuild = "pf-0.2.0-p3.1";
    public const string EditorBuild = "pf-0.2.0-p2.1";
    public const string SurveyBuild = "pf-0.2.0-p1.1";
    public const string MarkerBuild = "pf-0.2.0-p0.1";
    public static string UserDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.Create), "ParallaxFront");
}

public static class OutputFiles
{
    public static void RequireUnused(string path)
    {
        string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.Exists(target) || new FileInfo(target).LinkTarget != null)
            throw new IOException("Destination exists. Choose a new output path.");
        for (var dir = Directory.GetParent(target); dir != null; dir = dir.Parent)
        {
            if (dir.LinkTarget != null || dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new ValidationError("PATH", "Choose a destination outside links and reparse points.");
            if (File.Exists(dir.FullName)) throw new IOException("An output directory is a file.");
            if (dir.Exists && IsRecording(dir.FullName))
                throw new ValidationError("PATH", "Choose a destination outside existing recordings.");
        }
    }

    private static bool IsRecording(string folder)
    {
        // A lone match.json can be a scenario or screenshot metadata. Protect both recording
        // formats even if one of the three common files has been lost.
        bool match = File.Exists(Path.Combine(folder, "match.json"));
        bool initial = File.Exists(Path.Combine(folder, "initial.json"));
        return match && initial || (match || initial) && File.Exists(Path.Combine(folder, "mods.lock.json"));
    }

    public static void WriteNew(string path, ReadOnlySpan<byte> data)
    {
        string parent = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(parent);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(data);
    }

    public static byte[] Lines<T>(IEnumerable<T> rows)
    {
        using var memory = new MemoryStream();
        foreach (var row in rows)
        {
            memory.Write(JsonData.Write(row));
            memory.WriteByte((byte)'\n');
        }
        return memory.ToArray();
    }

    public static void Trace(string file, MatchSession session) =>
        WriteNew(file, Lines(session.Frames.Select(f => TraceRow.Project(f.State))));
}

internal sealed record RecordingHeader(int FormatVersion, string Build, string Ruleset,
    Guid MatchId, Guid? ParentId, Dictionary<string, string> Files);
internal sealed record StartData(ScenarioDraft Scenario, WorldState State, string[] Policies, int Seed, string GeneratorVersion);
internal sealed record Check(long Tick, string Sha256)
{
    public void Verify(string? line)
    {
        if (line == null) throw new ReplayError("checks.ndjson", "recorded tick", "missing", Tick);
        Check expected;
        try { expected = JsonData.Read<Check>(Encoding.UTF8.GetBytes(line)); }
        catch (ValidationError)
        { throw new ReplayError("checks.ndjson", "valid check", "malformed row", Tick); }
        if (expected.Tick != Tick)
            throw new ReplayError("checks.ndjson/tick", expected.Tick.ToString(), Tick.ToString(), Tick);
        if (expected.Sha256 != Sha256)
            throw new ReplayError("checks.ndjson", expected.Sha256.Length == 64 &&
                expected.Sha256.All(char.IsAsciiHexDigitLower) ? expected.Sha256 : "invalid", Sha256, Tick);
    }
}

public sealed class ReplayStore
{
    private readonly MatchSession session;
    private readonly string folder;
    private readonly string working;
    private readonly Dictionary<string, string> hashes = new(StringComparer.Ordinal);

    // Create the recording before starting the simulation. A partial directory is never offered for playback.
    public ReplayStore(string folder, MatchSession session)
    {
        if (session.IsReplay) throw new InvalidOperationException("Cannot record a replay.");
        this.session = session;
        this.folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        OutputFiles.RequireUnused(this.folder);
        working = this.folder + $".partial-{Guid.NewGuid():N}";
        Directory.CreateDirectory(working);
        foreach (var (file, data) in session.Content.Files.OrderBy(p => p.Key, StringComparer.Ordinal))
            Append("content/" + file, data.AsSpan());
        Append("mods.lock.json", JsonData.Write(session.Content.Lock));
        Append("initial.json", Initial(session));
        Append("inputs.ndjson", []);
    }

    private void Append(string name, ReadOnlySpan<byte> data)
    {
        OutputFiles.WriteNew(Inside(working, name), data);
        hashes.Add(name, JsonData.Digest(data));
    }

    private static byte[] Initial(MatchSession match) => JsonData.Write(new StartData(match.Content.Draft,
        match.Frames[0].State, ["keep", "keep"], match.Scenario.Seed, "manual-v1"));

    private static IEnumerable<Check> Checks(MatchSession match) =>
        match.Frames.Select(f => new Check(f.State.Tick, TraceRow.Project(f.State).Sha256));

    private static byte[] Results(MatchSession match)
    {
        var outcome = match.Result ?? throw new InvalidOperationException("Match has not ended.");
        return JsonData.Write(new
        {
            matchId = match.Id, outcome.Tick, outcome.Reason, outcome.Winner, outcome.Scores,
            ranks = new { a = outcome.Winner == "B" ? 2 : 1, b = outcome.Winner == "A" ? 2 : 1 },
            policies = Array.Empty<object>()
        });
    }

    public void Commit()
    {
        if (session.Result == null) throw new InvalidOperationException("Cannot finalize a running match.");
        Append("events.ndjson", OutputFiles.Lines(session.Events));
        Append("checks.ndjson", OutputFiles.Lines(Checks(session)));
        Append("result.json", Results(session));
        OutputFiles.WriteNew(Inside(working, "match.json"), JsonData.Write(new RecordingHeader(
            1, Product.Build, MarkerBoard.RuleId, session.Id, null, hashes)));
        try { Verify(working); }
        catch (ReplayError e) { throw new IOException("Could not verify newly written recording.", e); }
        Directory.Move(working, folder);
    }

    /// <summary>Load only the frozen pack tree, then independently run the rules from the saved placement.</summary>
    public static MatchSession Verify(string folder)
    {
        try
        {
            return VerifyRecording(Path.GetFullPath(folder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ValidationError)
        {
            string code = e is ValidationError v ? v.Code : "MISSING";
            throw new ReplayError("recording", "valid readable data", code);
        }
    }

    private static MatchSession VerifyRecording(string folder)
    {
        var header = JsonData.Read<RecordingHeader>(ReadInside(folder, "match.json", DataLimit));
        if (header.FormatVersion != 1 || header.Build is not
            (Product.Build or Product.PlannerBuild or Product.OperationBuild or Product.ArenaBuild or
             Product.ExerciseBuild or Product.AnalysisBuild or Product.PhaseBuild or Product.EditorBuild or
             Product.SurveyBuild or Product.MarkerBuild) ||
            header.Ruleset != MarkerBoard.RuleId || header.MatchId == Guid.Empty || header.ParentId != null)
            throw new ReplayError("compatibility", Product.Build + "/" + MarkerBoard.RuleId, "unsupported");

        // Never use untrusted keys from match.json as paths. The only other path source is the validated manifest.
        HashSet<string> checkedPaths = new(StringComparer.Ordinal);
        void CompareFile(string path, ReadOnlySpan<byte> bytes)
        {
            if (!header.Files.TryGetValue(path, out string? hash) || hash == null || hash.Length != 64 ||
                hash.Any(c => !char.IsAsciiHexDigitLower(c)))
                throw new ReplayError(path, "SHA-256", "invalid or absent");
            var actual = JsonData.Digest(bytes);
            if (hash != actual) throw new ReplayError(path, hash, actual);
            checkedPaths.Add(path);
        }
        byte[] ReadFile(string name)
        {
            byte[] bytes = ReadInside(folder, name, DataLimit);
            CompareFile(name, bytes);
            return bytes;
        }
        static void Same(string target, byte[] expected, byte[] actual, long? tick = null)
        {
            if (!expected.AsSpan().SequenceEqual(actual))
                throw new ReplayError(target, JsonData.Digest(expected), JsonData.Digest(actual), tick);
        }

        byte[] lockBytes = ReadFile("mods.lock.json");
        var locked = JsonData.Read<ContentLock>(lockBytes);
        if (locked.LockVersion != 1 || locked.Packs.Length is 0 or > MaxPacks || locked.Packs.Any(p => p == null))
            throw new ReplayError("mods.lock.json", "lock v1", "invalid");
        var profile = new Profile(1, locked.Packs.Select(p => new PackRef(p.Id, p.Version)).ToImmutableArray(),
            locked.Scenario, locked.Palette);
        var content = new PackResolver(Inside(folder, "content")).Resolve(profile);
        foreach (var (path, bytes) in content.Files) CompareFile("content/" + path, bytes.AsSpan());
        Same("mods.lock.json", lockBytes, JsonData.Write(content.Lock));
        var initialBytes = ReadFile("initial.json");
        var initial = JsonData.Read<StartData>(initialBytes);
        ScenarioCompiler.Compile(initial.Scenario);
        var restored = content.Draft;
        foreach (var unit in initial.Scenario.Units) restored = restored.Place(unit.Id, unit.X);
        var match = new MatchSession(content with { Draft = restored }, header.MatchId);
        Same("initial.json", initialBytes, Initial(match), 0);
        Same("inputs.ndjson", ReadFile("inputs.ndjson"), []);
        match.Finish();

        byte[] recordedChecks = ReadFile("checks.ndjson");
        using var lines = new StringReader(Encoding.UTF8.GetString(recordedChecks));
        foreach (var actual in Checks(match)) actual.Verify(lines.ReadLine());
        if (lines.ReadLine() != null) throw new ReplayError("checks.ndjson", "end", "extra tick", match.Tick + 1);
        Same("events.ndjson", ReadFile("events.ndjson"), OutputFiles.Lines(match.Events));
        Same("result.json", ReadFile("result.json"), Results(match), match.Tick);
        if (checkedPaths.Count != header.Files.Count) throw new ReplayError("match.json", "declared files only", "extra file");
        return match;
    }
}
