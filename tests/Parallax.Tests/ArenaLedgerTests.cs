using System.Text.Json.Nodes;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Tests;

public sealed class ArenaLedgerTests
{
    private const string Events = "events.ndjson";
    private const string Header = "match.json";

    private static FieldSession Save(Sandbox box, int terminals, bool cargo = false)
    {
        var library = new FieldLibrary(Sandbox.Input("content"), box.At("home"));
        var grid = FieldGenerator.Empty(12, 12);
        GearNode Gear(int index) => index < terminals ? ArenaGear.Preset(FieldGear.Default, index)
            : cargo ? CargoGear.Preset(FieldGear.Default, index) : FieldGear.Default;
        var a = new string('A', 48);
        var b = new string('B', 48);
        var content = library.BuiltIn("ground").Edit(grid with
        {
            TimeLimitSeconds = 8, ScoreRule = new(1, 4, 1000, "share"),
            Teams = [grid.Teams[0] with { Id = a }, grid.Teams[1] with { Id = b }],
            Roster = [new(new string('U', 48), a, "rover", new(1, 1, 2), true, 0, Equipment: Gear(0)),
                new(new string('V', 48), b, "rover", new(9, 1, 2), true, 0, Equipment: Gear(1))],
            Tasks = [new("regular", "collect", "ground", 5, 2, 0)]
        });
        var game = new FieldSession(content);
        var recording = new FieldRecording(box.At("match"), game);
        game.Finish();
        recording.Commit();
        return game;
    }

    private static void EditHeader(string directory, Action<JsonNode> edit)
    {
        string path = Path.Combine(directory, Header);
        var header = JsonNode.Parse(File.ReadAllBytes(path))!;
        edit(header);
        File.WriteAllBytes(path, JsonData.Write(header));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void StreamMatchesCanonicalNdjsonAndHeaderDigest(int terminals)
    {
        using var box = new Sandbox();
        var saved = Save(box, terminals);
        var bytes = File.ReadAllBytes(box.At("match/" + Events));
        var header = JsonNode.Parse(File.ReadAllBytes(box.At("match/" + Header)))!;
        Assert.Equal(OutputFiles.Lines(saved.Events), bytes);
        Assert.Equal(JsonData.Digest(bytes), (string?)header["files"]![Events]);
        var receipts = saved.Events.Where(e => e.Reason.StartsWith("arena-", StringComparison.Ordinal)).ToArray();
        Assert.Equal(terminals * 2, receipts.Length);
        Assert.All(receipts, e => Assert.InRange(JsonData.Write(e).Length + 1, 1, 320));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ReadLimitCountsOnlyMountedTerminalsAndCompletedRounds(int terminals)
    {
        using var box = new Sandbox();
        Save(box, terminals);
        int limit = 64 * 1024 * 1024 + terminals * (8 / 3) * 320;
        string path = box.At("match/" + Events);
        using (var file = File.OpenWrite(path)) file.SetLength(limit);
        Assert.Equal(Events, Assert.Throws<ReplayError>(() => FieldRecording.Verify(box.At("match"))).Target);
        using (var file = File.OpenWrite(path)) file.SetLength(limit + 1);
        var error = Assert.Throws<ReplayError>(() => FieldRecording.Verify(box.At("match")));
        Assert.Equal("SIZE", error.Actual);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("long")]
    [InlineData("changed")]
    public void UpdatingTheEnvelopeCannotHideEventEdits(string alteration)
    {
        using var box = new Sandbox();
        Save(box, 2);
        string path = box.At("match/" + Events);
        byte[] original = File.ReadAllBytes(path);
        byte[] changed = alteration switch
        {
            "short" => original[..^1],
            "long" => [.. original, 10],
            _ => [.. original[..7], 99, .. original[8..]]
        };
        File.WriteAllBytes(path, changed);
        var stale = Assert.Throws<ReplayError>(() => FieldRecording.Verify(box.At("match")));
        Assert.Equal(JsonData.Digest(original), stale.Expected);
        Assert.Equal(JsonData.Digest(changed), stale.Actual);
        EditHeader(box.At("match"), header => header["files"]![Events] = JsonData.Digest(changed));
        var error = Assert.Throws<ReplayError>(() => FieldRecording.Verify(box.At("match")));
        Assert.Equal(Events, error.Target);
        Assert.Equal(JsonData.Digest(changed), error.Expected);
        Assert.Equal(JsonData.Digest(original), error.Actual);
    }

    [ModLimitTests.LargeModFact]
    public void FullRosterCanCommitAndVerifyAboveTheLegacyEventLimit()
    {
        using var box = new Sandbox();
        const int rounds = 280;
        var library = new FieldLibrary(Sandbox.Input("content"), box.At("home"));
        var grid = FieldGenerator.Empty(32, 32);
        var a = new string('A', 48);
        var b = new string('B', 48);
        var terminal = new GearNode("rig", [new("arena-01", [])]);
        var content = library.BuiltIn("ground").Edit(grid with
        {
            TimeLimitSeconds = rounds * 3, ScoreRule = new(1, 2, 100000, "share"),
            Teams = [grid.Teams[0] with { Id = a, Budget = 50000 }, grid.Teams[1] with { Id = b, Budget = 50000 }],
            Roster = [.. Enumerable.Range(0, 1024).Select(i => new FieldUnit(
                new string('U', 44) + FormattableString.Invariant($"{i:D4}"), i % 2 == 0 ? a : b, "rover",
                new(i % 32, 1, i / 32), true, 0, Equipment: terminal))],
            Tasks = [new("regular", "collect", "ground", 0, 0, 0)]
        });
        var game = new FieldSession(content);
        var recording = new FieldRecording(box.At("match"), game);
        game.Finish();
        Assert.Equal(rounds * 1024, game.Events.Count(e => e.Reason.StartsWith("arena-", StringComparison.Ordinal)));
        recording.Commit(); // Includes a second simulation and a byte-for-byte verification before publishing.
        Assert.True(new FileInfo(box.At("match/" + Events)).Length > 64 * 1024 * 1024);
    }

    [Fact]
    public void EventLogCannotBeALinkEvenIfBytesMatch()
    {
        if (OperatingSystem.IsWindows()) return;
        using var box = new Sandbox();
        Save(box, 2);
        var path = box.At("match/" + Events);
        File.Move(path, box.At(Events));
        File.CreateSymbolicLink(path, box.At(Events));
        var error = Assert.Throws<ReplayError>(() => FieldRecording.Verify(box.At("match")));
        Assert.Equal("PATH", error.Actual);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void P5AcceptsAnExistingGameAndBranchButCannotClaimNewEquipment(bool cargo)
    {
        using var box = new Sandbox();
        var parent = Save(box, 0);
        var child = FieldRecording.Branch(parent, 1, parent.Scenario.Teams[0].Id, "bonus", box.At("child"));
        foreach (var name in new[] { "match", "child" })
        {
            EditHeader(box.At(name), h => h["build"] = Product.ExerciseBuild);
            Assert.Equal(name == "match" ? parent.Id : child.Id, FieldRecording.Verify(box.At(name)).Id);
        }

        using var newer = new Sandbox();
        Save(newer, cargo ? 0 : 1, cargo);
        EditHeader(newer.At("match"), h => h["build"] = Product.ExerciseBuild);
        Assert.Equal("compatibility", Assert.Throws<ReplayError>(() => FieldRecording.Verify(newer.At("match"))).Target);
    }
}
