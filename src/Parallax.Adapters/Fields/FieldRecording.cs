using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Serialization;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.App.Planning;
using Parallax.Core.Fields;
using static Parallax.Adapters.BoundedFiles;

namespace Parallax.Adapters.Fields;

internal sealed record FieldInitial(FieldScenario Scenario, SurveyState State)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ModelId { get; init; }
}

/// <summary>A versioned field recording. Verify never searches the user's installed packs.</summary>
public sealed partial class FieldRecording
{
    private const int StateLimit = 24 * 1024 * 1024;
    private const int InputLimit = 8 * 1024 * 1024;
    private const string ModelCallsFile = "model-calls.json";
    private const int ModelCallsLimit = 12 * 1024 * 1024;
    private const int EventLimit = 64 * 1024 * 1024;
    private readonly string target;
    private readonly string partial;
    private readonly FieldSession game;
    private readonly Dictionary<string, string> files = new(StringComparer.Ordinal);
    private readonly List<Check> checks = [];
    private bool finished;
    public string Target => target;

    public FieldRecording(string directory, FieldSession session)
    {
        if (session.Tick != 0 || session.IsReplay) throw new InvalidOperationException("Record from the start of a new match.");
        game = session;
        target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        OutputFiles.RequireUnused(target);
        partial = target + ".partial-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(partial);
        foreach (var (name, data) in game.Content.Files.OrderBy(p => p.Key, StringComparer.Ordinal))
            Put("content/" + name, data.AsSpan());
        Put("mods.lock.json", JsonData.Write(game.Content.Lock));
        Put("initial.json", Initial(game), StateLimit);
        checks.Add(Project(game.State));
        game.Committed += Record;
    }

    private void Put(string path, ReadOnlySpan<byte> data, int limit = DataLimit)
    {
        if (data.Length > limit) throw new IOException("Recording exceeds supported file size.");
        OutputFiles.WriteNew(Inside(partial, path), data);
        files.Add(path, JsonData.Digest(data));
    }

    private static byte[] Initial(FieldSession session) => JsonData.Write(new FieldInitial(session.Scenario, session.InitialState) { ModelId = session.ModelId });
    private static Check Project(SurveyState state) => new(state.Tick, JsonData.Digest(JsonData.Write(state)));
    private static bool ShouldCheck(SurveyState s) => s.Tick % 10 == 0 || s.Result != null;
    private void Record(SurveyFrame frame)
    {
        if (ShouldCheck(frame.State)) checks.Add(Project(frame.State));
    }

    private static byte[] Result(FieldSession session, bool legacy = false)
    {
        var outcome = session.Result ?? throw new InvalidOperationException("Match must finish before saving.");
        var teams = session.State.Teams.Select(t => new
        {
            t.Id, t.Score, t.Policy, rank = session.State.Teams.Count(other => other.Score > t.Score) + 1
        });
        if (legacy) return JsonData.Write(new { matchId = session.Id, outcome.Tick, outcome.Reason, outcome.Winner, teams });
        return JsonData.Write(new
        {
            matchId = session.Id, outcome.Tick, outcome.Reason, outcome.Winner, teams, policies = session.Inputs
        });
    }

    private static string SnapshotPath(FieldCheckpoint point) => $"snapshots/{point.State.Tick:D6}.json";

    private static IReadOnlyList<PhaseBatch> ReadBatches(byte[] data, int maximum)
    {
        List<PhaseBatch> batches = [];
        var remaining = data.AsSpan();
        while (!remaining.IsEmpty)
        {
            int end = remaining.IndexOf((byte)'\n');
            if (end < 1 || end > 8192 || batches.Count >= maximum)
                throw new ReplayError("inputs.ndjson", "one line per scheduled phase", "invalid");
            batches.Add(JsonData.Read<PhaseBatch>(remaining[..end]));
            remaining = remaining[(end + 1)..];
        }
        return batches;
    }

    public void Commit()
    {
        if (finished || game.Result == null) throw new InvalidOperationException("Recording is not ready.");
        game.Committed -= Record;
        if (game.Origin != null) Put("branch.json", JsonData.Write(game.Origin));
        Put("inputs.ndjson", OutputFiles.Lines(game.Inputs), InputLimit);
        if (game.ModelCalls.Count != 0) Put(ModelCallsFile, JsonData.Write(game.ModelCalls), ModelCallsLimit);
        foreach (var point in game.Checkpoints)
            Put(SnapshotPath(point), JsonData.Write(point), StateLimit);
        Put("checks.ndjson", OutputFiles.Lines(checks));
        PutEvents();
        Put("result.json", Result(game), InputLimit);
        var header = new RecordingHeader(3, Product.Build, FieldScenario.Rule, game.Id, game.Origin?.ParentId, files);
        OutputFiles.WriteNew(Inside(partial, "match.json"), JsonData.Write(header));
        try { Verify(partial); }
        catch (ReplayError e) { throw new IOException("New recording failed verification.", e); }
        Directory.Move(partial, target);
        finished = true;
    }

    // Saving may fail after some files have been written. Keep the complete session in
    // memory and re-create it into fresh staging before committing the retry.
    public static void SaveFinished(string directory, FieldSession game) => Recreate(directory, game);

    private static FieldSession Recreate(string directory, FieldSession game)
    {
        if (game.Result == null) throw new InvalidOperationException("Match must finish before saving.");
        var session = new FieldSession(game.Content, game.Id, game.ModelId, game.Origin);
        var next = new FieldRecording(directory, session);
        session.FinishRecorded(game.Inputs);
        foreach (var call in game.ModelCalls) session.RecordModelCall(call);
        if (Project(session.State) != Project(game.State)) throw new IOException("Retry did not reproduce this match.");
        if (!session.Events.SequenceEqual(game.Events)) throw new IOException("Event history differs from the completed match.");
        next.Commit();
        return session;
    }

    public static FieldSession Verify(string directory)
    {
        try { return VerifyContent(Path.GetFullPath(directory)); }
        catch (Exception e) when (e is ValidationError or IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new ReplayError("field-recording", "readable and supported data",
                e is ValidationError v ? v.Code : "MISSING");
        }
    }

    private static FieldSession VerifyContent(string directory)
    {
        var header = JsonData.Read<RecordingHeader>(ReadInside(directory, "match.json", DataLimit));
        bool legacy = header.FormatVersion == 2 && header.Build is Product.SurveyBuild or Product.EditorBuild;
        // The field format stayed at v3 while new releases added optional capabilities.
        bool supportsUsage = header.Build is Product.Build or Product.PlannerBuild;
        bool supportsArena = supportsUsage || header.Build is Product.OperationBuild or Product.ArenaBuild;
        bool supportsBranch = supportsArena || header.Build is Product.ExerciseBuild or Product.AnalysisBuild;
        bool current = header.FormatVersion == 3 && (supportsBranch || header.Build == Product.PhaseBuild);
        if (!legacy && !current || header.Ruleset != FieldScenario.Rule || header.MatchId == Guid.Empty ||
            header.ParentId != null && !supportsBranch)
            throw new ReplayError("compatibility", Product.Build + "/" + FieldScenario.Rule, "unsupported");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        void CheckDigest(string name, string actual)
        {
            if (!header.Files.TryGetValue(name, out var expected) || expected == null || expected.Length != 64 ||
                expected.Any(c => !char.IsAsciiHexDigitLower(c)))
                throw new ReplayError(name, "SHA-256", "invalid or absent");
            if (actual != expected) throw new ReplayError(name, expected, actual);
            seen.Add(name);
        }
        byte[] Get(string name, int max = DataLimit)
        {
            var data = ReadInside(directory, name, max);
            CheckDigest(name, JsonData.Digest(data));
            return data;
        }
        static void Same(string name, ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, long? tick = null)
        {
            if (!expected.SequenceEqual(actual)) throw new ReplayError(name, JsonData.Digest(expected), JsonData.Digest(actual), tick);
        }

        byte[] config = Get("mods.lock.json");
        var locked = JsonData.Read<ContentLock>(config);
        if (locked.LockVersion != 1 || locked.Packs.Length is < 1 or > MaxPacks || locked.Packs.Any(p => p == null))
            throw new ReplayError("mods.lock.json", "lock v1", "invalid");
        var profile = new Profile(1, locked.Packs.Select(p => new PackRef(p.Id, p.Version)).ToImmutableArray(),
            locked.Scenario, locked.Palette);
        byte[] initialBytes = Get("initial.json", StateLimit);
        var initial = JsonData.Read<FieldInitial>(initialBytes);
        var content = new PackResolver(Inside(directory, "content")).ResolveField(profile, initial.Scenario);
        Same("mods.lock.json", config, JsonData.Write(content.Lock));
        foreach (var (name, bytes) in content.Files) CheckDigest("content/" + name, JsonData.Digest(bytes.AsSpan()));

        if (!supportsArena && content.Draft.Roster.Any(u =>
            u.Equipment?.At("arena") != null || u.Equipment?.At("pack") != null))
            throw new ReplayError("compatibility", Product.Build + "/" + FieldScenario.Rule, "unsupported");

        var origin = header.ParentId == null ? null : JsonData.Read<FieldBranch>(Get("branch.json"));
        if (origin?.ParentId != header.ParentId)
            throw new ReplayError("branch.json", "matching parent ID", "mismatch");
        var session = new FieldSession(content, header.MatchId, legacy ? null : initial.ModelId, origin);
        Same("initial.json", initialBytes, Initial(session), 0);
        byte[] inputBytes = Get("inputs.ndjson", InputLimit);
        if (legacy) Same("inputs.ndjson", inputBytes, []);
        var batches = ReadBatches(inputBytes, session.Scenario.PhaseTimesSeconds.Length + (origin?.Changes.Length ?? 0));
        using var lines = new StringReader(Encoding.UTF8.GetString(Get("checks.ndjson")));
        void Inspect(SurveyState s)
        {
            if (ShouldCheck(s)) Project(s).Verify(lines.ReadLine());
        }
        Inspect(session.State);
        session.Committed += frame => Inspect(frame.State);
        try
        {
            if (legacy)
            {
                // P1/P2 could only generate automatic "keep" phases. Never wait for external input on replay.
                if (session.Scenario.PhaseTimesSeconds.Length > 0 && session.Scenario.Teams.Any(t => t.Phase != "keep"))
                    throw new ReplayError("compatibility", "legacy scheduling", "interactive phase");
                session.Finish();
            }
            else session.FinishRecorded(batches);
        }
        catch (ValidationError e)
        {
            throw new ReplayError("inputs.ndjson", "valid simultaneous batch", e.Code, session.Tick);
        }
        if (supportsUsage &&
            (header.Files.ContainsKey(ModelCallsFile) || File.Exists(Path.Combine(directory, ModelCallsFile))))
        {
            var bytes = Get(ModelCallsFile, ModelCallsLimit);
            try
            {
                var calls = JsonData.Read<FieldModelCall[]>(bytes);
                if (calls.Length == 0 || calls.Length > (batches.Count + 1) * session.Scenario.Teams.Length)
                    throw new ReplayError(ModelCallsFile, "one entry per team and decision at most", "invalid length");
                foreach (var call in calls) session.RecordModelCall(call);
                Same(ModelCallsFile, bytes, JsonData.Write(session.ModelCalls));
            }
            catch (ValidationError e)
            {
                throw new ReplayError(ModelCallsFile, "valid model usage metadata", e.Code);
            }
        }
        if (!legacy)
        {
            List<FieldCheckpoint> restored = [];
            foreach (var point in session.Checkpoints)
            {
                string path = SnapshotPath(point);
                var bytes = Get(path, StateLimit);
                Same(path, bytes, JsonData.Write(point), point.State.Tick);
                restored.Add(JsonData.Read<FieldCheckpoint>(bytes));
            }
            session.RestoreCheckpoints(restored);
        }
        if (lines.ReadLine() != null) throw new ReplayError("checks.ndjson", "end", "extra tick", session.Tick + 1);
        VerifyEvents(directory, session, CheckDigest);
        Same("result.json", Get("result.json", InputLimit), Result(session, legacy), session.Tick);
        if (header.Files.Count != seen.Count) throw new ReplayError("match.json", "known files", "extra");
        return session;
    }
}
