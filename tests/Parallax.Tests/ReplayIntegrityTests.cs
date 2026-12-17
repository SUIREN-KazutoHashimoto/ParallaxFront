using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Parallax.Adapters;
using Parallax.App;
using Parallax.Core;

namespace Parallax.Tests;

public sealed class ReplayIntegrityTests : IDisposable
{
    private const string Palette = "content/example.latebell/palettes/orchid.json";
    private readonly Sandbox box = new();
    private string Folder => box.At("record");
    private string Saved(string name) => Path.Combine(Folder, name);

    public ReplayIntegrityTests() => box.CopyPacks();
    public void Dispose() => box.Dispose();

    private MatchSession NewMatch() => new(box.Resolver.Resolve(box.Profile()));

    private MatchSession Record()
    {
        var match = NewMatch();
        var writer = new ReplayStore(Folder, match);
        match.Finish();
        writer.Commit();
        return match;
    }

    private static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private void EditHeader(Action<JsonObject> edit)
    {
        var path = Saved("match.json");
        var header = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
        edit(header);
        File.WriteAllText(path, header.ToJsonString());
    }

    private void Rehash(string name) => EditHeader(h => h["files"]![name] = Hash(Saved(name)));

    [Theory]
    [InlineData("match.json")]
    [InlineData("mods.lock.json")]
    [InlineData("initial.json")]
    public void NestedOutputIsRejectedEvenInADamagedRecording(string removed)
    {
        Record();
        File.Move(Saved(removed), box.At("missing"));
        var error = Assert.Throws<ValidationError>(() => new ReplayStore(Saved("new/copy"), NewMatch()));
        Assert.Equal("PATH", error.Code);
        Assert.False(Directory.Exists(Saved("new")));
    }

    [Fact]
    public void UnrelatedMatchJsonDoesNotBlockNewRecordings()
    {
        File.WriteAllText(box.At("match.json"), "{}");
        var session = Record();
        Assert.Equal(session.Id, ReplayStore.Verify(Folder).Id);
        Assert.Equal("{}", File.ReadAllText(box.At("match.json")));
    }

    [Fact]
    public void P8MarkerRecordingStillReplaysWithoutRewriting()
    {
        var original = Record();
        EditHeader(h => h["build"] = "pf-0.6.0-p8.1");
        string before = Hash(Saved("match.json"));
        Assert.Equal(original.Result, ReplayStore.Verify(Folder).Result);
        Assert.Equal(before, Hash(Saved("match.json")));
    }

    [Fact]
    public void ManualPlacementAndFrozenContentSurviveUpdateAndRemoval()
    {
        var prep = new Preparation(box.Resolver.Resolve(box.Profile()));
        prep.Place("A1", 8);
        prep.Place("B1", 7);
        var match = new MatchSession(prep.Content with { Draft = prep.Draft });
        var writer = new ReplayStore(Folder, match);
        match.Play();
        match.Advance(TimeSpan.FromSeconds(2));

        var source = box.At("mods/example.latebell/palettes/orchid.json");
        File.WriteAllText(source, File.ReadAllText(source).Replace("#8150C9", "#CA4C35"));
        Assert.Equal("#CA4C35", NewMatch().Content.Palette.TeamA);
        match.Finish();
        writer.Commit();
        Assert.Equal(new Outcome(100, "score", "B", new(0, 1)), match.Result);
        Assert.Equal("#8150C9", ReplayStore.Verify(Folder).Content.Palette.TeamA);

        Directory.Delete(box.At("mods"), recursive: true);
        Directory.Delete(box.At("profiles"), recursive: true);
        var replay = ReplayStore.Verify(Folder).Replay();
        Assert.Equal(match.Id, replay.Id);
        Assert.Equal([8, 7], replay.Frames[0].State.Units.Select(u => u.Self.X));
        Assert.Equal(match.Frames.Select(f => TraceRow.Project(f.State).Sha256),
                     replay.Frames.Select(f => TraceRow.Project(f.State).Sha256));
        replay.Seek(70);
        Assert.Equal(80, replay.Observe(new(Perspective.All)).MarkerX);
        Assert.Equal(60, replay.Observe(new(Perspective.Unit, "B1")).MarkerX);
        replay.Finish();
        Assert.Equal(match.Result, replay.Result);
        Assert.Throws<InvalidOperationException>(() => new ReplayStore(box.At("copy"), replay));
    }

    [Theory]
    [InlineData("match.json")]
    [InlineData("mods.lock.json")]
    [InlineData("initial.json")]
    [InlineData("inputs.ndjson")]
    [InlineData("events.ndjson")]
    [InlineData("checks.ndjson")]
    [InlineData("result.json")]
    [InlineData("content/pf.base/manifest.json")]
    [InlineData("content/example.latebell/scenarios/late-bell.json")]
    [InlineData(Palette)]
    public void MissingRecordingFileIsNotReplacedFromInstalledData(string name)
    {
        Record();
        File.Delete(Saved(name));
        Assert.Throws<ReplayError>(() => ReplayStore.Verify(Folder));
        Assert.False(File.Exists(Saved(name)));
    }

    [Fact]
    public void ModifiedColorFailsBothFileHashAndPackLock()
    {
        Record();
        var path = Saved(Palette);
        string original = Hash(path);
        File.WriteAllText(path, File.ReadAllText(path).Replace("#8150C9", "#8150C8"));
        var failure = Assert.Throws<ReplayError>(() => ReplayStore.Verify(Folder));
        Assert.Equal(Palette, failure.Target);
        Assert.Equal(original, failure.Expected);
        Assert.Equal(Hash(path), failure.Actual);
        Rehash(Palette);
        Assert.Equal("mods.lock.json", Assert.Throws<ReplayError>(() => ReplayStore.Verify(Folder)).Target);
    }

    [Theory]
    [InlineData("formatVersion", "2")]
    [InlineData("build", "\"obsolete\"")]
    [InlineData("ruleset", "\"marker-v2\"")]
    public void CompatibilityIsCheckedBeforeLoadingContent(string field, string value)
    {
        Record();
        EditHeader(h => h[field] = JsonNode.Parse(value));
        File.Delete(Saved(Palette));
        Assert.Equal("compatibility", Assert.Throws<ReplayError>(() => ReplayStore.Verify(Folder)).Target);
    }

    [Fact]
    public void HashInventoryCannotOmitOrIntroducePaths()
    {
        Record();
        string digest = Hash(Saved(Palette));
        EditHeader(h => h["files"]!.AsObject().Remove(Palette));
        Assert.Equal(Palette, Assert.Throws<ReplayError>(() => ReplayStore.Verify(Folder)).Target);
        Rehash(Palette);
        EditHeader(h => h["files"]!["../unrelated.json"] = digest);
        Assert.Throws<ReplayError>(() => ReplayStore.Verify(Folder));
    }

    [Fact]
    public void SymlinksAreRejectedEvenWithIdenticalBytes()
    {
        if (OperatingSystem.IsWindows()) return; // Developer mode or link privileges may be unavailable.
        Record();
        string alias = box.At("linked-record");
        Directory.CreateSymbolicLink(alias, Folder);
        Assert.Equal("PATH", Assert.Throws<ReplayError>(() => ReplayStore.Verify(alias)).Actual);
        var external = box.At("palette.json");
        File.Move(Saved(Palette), external);
        File.CreateSymbolicLink(Saved(Palette), external);
        Assert.Equal("PATH", Assert.Throws<ReplayError>(() => ReplayStore.Verify(Folder)).Actual);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckIndexAndMalformedRowsIdentifyTheFirstBrokenTick(bool malformed)
    {
        Record();
        const string file = "checks.ndjson";
        var lines = File.ReadAllLines(Saved(file));
        lines[70] = malformed ? "{" : lines[70].Replace("\"tick\":70", "\"tick\":31");
        File.WriteAllLines(Saved(file), lines);
        Rehash(file);
        var failure = Assert.Throws<ReplayError>(() => ReplayStore.Verify(Folder));
        Assert.Equal(70, failure.Tick);
        Assert.Equal(malformed ? "malformed row" : "70", failure.Actual);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(70)]
    [InlineData(100)]
    public void RehashedChecksReportFirstDivergence(int tick)
    {
        var match = Record();
        const string name = "checks.ndjson";
        var lines = File.ReadAllLines(Saved(name));
        string expected = new('a', 64);
        var row = JsonNode.Parse(lines[tick])!;
        row["sha256"] = expected;
        lines[tick] = row.ToJsonString();
        File.WriteAllText(Saved(name), string.Join('\n', lines) + "\n");
        Rehash(name);
        var failure = Assert.Throws<ReplayError>(() => ReplayStore.Verify(Folder));
        Assert.Equal(name, failure.Target);
        Assert.Equal(tick, failure.Tick);
        Assert.Equal(expected, failure.Expected);
        Assert.Equal(TraceRow.Project(match.Frames[tick].State).Sha256, failure.Actual);
    }

    [Theory]
    [InlineData("inputs.ndjson")]
    [InlineData("events.ndjson")]
    [InlineData("result.json")]
    public void RehashedFilesMustStillAgreeWithSimulation(string name)
    {
        Record();
        if (name == "result.json")
        {
            var result = JsonNode.Parse(File.ReadAllBytes(Saved(name)))!;
            result["winner"] = "A";
            File.WriteAllText(Saved(name), result.ToJsonString());
        }
        else File.AppendAllText(Saved(name), "{}\n");
        Rehash(name);
        Assert.Equal(name, Assert.Throws<ReplayError>(() => ReplayStore.Verify(Folder)).Target);
    }

    [Fact]
    public void IncompleteAndCorruptWorkingCopiesAreNotPublished()
    {
        var match = NewMatch();
        var writer = new ReplayStore(Folder, match);
        Assert.Throws<InvalidOperationException>(writer.Commit);
        var working = Assert.Single(Directory.GetDirectories(box.Root, "record.partial-*"));
        Assert.Throws<ReplayError>(() => ReplayStore.Verify(working));
        File.AppendAllText(Path.Combine(working, "initial.json"), " ");
        match.Finish();
        Assert.Throws<IOException>(writer.Commit);
        Assert.False(Directory.Exists(Folder));
        Assert.Equal("B", match.Result!.Winner);
        var retry = new ReplayStore(Folder, match);
        retry.Commit();
        Assert.Equal(match.Id, ReplayStore.Verify(Folder).Id);
    }

    [Fact]
    public void CompetingCommitsCannotReplaceTheFirstRecording()
    {
        var other = NewMatch();
        var pending = new ReplayStore(Folder, other);
        var winner = Record();
        string original = Hash(Saved("match.json"));
        other.Finish();
        Assert.Throws<IOException>(pending.Commit);
        Assert.Throws<IOException>(() => new ReplayStore(Folder, other));
        Assert.Equal(original, Hash(Saved("match.json")));
        Assert.Equal(winner.Id, ReplayStore.Verify(Folder).Id);
    }
}
