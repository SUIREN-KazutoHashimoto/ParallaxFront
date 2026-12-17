using System.Text;
using System.Text.Json.Nodes;
using Parallax.Adapters;
using Parallax.App;

namespace Parallax.Tests;

internal sealed class Sandbox : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("parallax-").FullName;
    public string At(string relative) => Path.Combine(Root, relative);
    public static string Input(string relative) => Path.Combine(AppContext.BaseDirectory, relative);
    public void CopyPacks(bool reverse = false)
    {
        foreach (var path in reverse ? new[] { "examples", "content" } : new[] { "content", "examples" })
            Copy(Input(path), Root);
    }

    public static void Copy(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    public Profile Profile(string name = "late-bell") => PackResolver.LoadProfile(At($"profiles/{name}.json"));
    public PackResolver Resolver => new(At("mods"));
    public void Dispose() => Directory.Delete(Root, true);
}

public class ModTests
{
    [Theory]
    [InlineData("boundary", 90)]
    [InlineData("late-bell", 100)]
    public void ResolvePacksInCanonicalOrder(string name, long end)
    {
        foreach (bool reverse in new[] { true, false })
        {
            using var box = new Sandbox();
            box.CopyPacks(reverse);
            var content = box.Resolver.Resolve(box.Profile(name));
            var expected = JsonNode.Parse(File.ReadAllText(Sandbox.Input($"fixtures/mods/{name}.lock.json")));
            Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(JsonData.Write(content.Lock))));
            Assert.Equal(end, SimulationTests.Simulate(content.Draft)[^1].State.Tick);
        }
    }

    [Fact]
    public void NegativeCasesAreRejectedWithoutChangingConfiguredProfileOrEdits()
    {
        var cases = JsonNode.Parse(File.ReadAllText(Sandbox.Input("fixtures/mods/cases.json")))!.AsArray();
        Assert.Equal(10, cases.Count);
        foreach (var test in cases)
        {
            using var box = new Sandbox();
            box.CopyPacks();
            var prep = new Preparation(box.Resolver.Resolve(box.Profile("boundary")));
            prep.Place("B1", 3);
            var saved = prep.Draft;
            var before = prep.Content;

            var path = test!["path"]!.AsArray();
            var pack = (string)path[0]! == "catalog";
            var file = box.At(pack ? $"mods/{(string)path[1]!}/manifest.json" : "profiles/late-bell.json");
            var top = JsonNode.Parse(File.ReadAllBytes(file))!;
            var node = top;
            foreach (var step in path.Skip(pack ? 2 : 1).SkipLast(1))
                node = node is JsonArray ? node[(int)step!]! : node[(string)step!]!;
            node[(string)path[^1]!] = test["value"]?.DeepClone();
            File.WriteAllText(file, top.ToJsonString());

            var error = Assert.Throws<ValidationError>(() => prep.Select(box.Resolver, box.Profile()));
            Assert.Equal((string)test["expect"]!, error.Code);
            Assert.Same(saved, prep.Draft);
            Assert.Same(before, prep.Content);
        }
    }

    [Fact]
    public void ColorOnlyChangesPackHashWhileScheduleChangesResult()
    {
        using var box = new Sandbox();
        box.CopyPacks();
        var profile = box.Profile();
        var before = box.Resolver.Resolve(profile);
        string palette = box.At("mods/example.latebell/palettes/orchid.json");
        string raw = File.ReadAllText(palette);
        File.WriteAllText(palette, raw.ReplaceLineEndings("\r\n"));
        Assert.Equal(before.Lock.Packs[1], box.Resolver.Resolve(profile).Lock.Packs[1]);
        File.WriteAllText(palette, raw.Replace("#8150C9", "#CA4C35"));
        var after = box.Resolver.Resolve(profile);
        Assert.NotEqual(before.Lock.Packs[1], after.Lock.Packs[1]);
        Assert.Equal(before.Lock.Packs[0], after.Lock.Packs[0]);
        Assert.Equal("#8150C9", before.Palette.TeamA);
        Assert.Equal("#CA4C35", after.Palette.TeamA);
        static IEnumerable<string> Hashes(MatchContent match) =>
            SimulationTests.Simulate(match.Draft).Select(f => TraceRow.Project(f.State).Sha256);
        Assert.Equal(Hashes(before), Hashes(after));

        var scenario = box.At("mods/example.latebell/scenarios/late-bell.json");
        File.WriteAllText(scenario, File.ReadAllText(scenario).Replace("\"tick\": 81", "\"tick\": 76"));
        Assert.Equal(95, SimulationTests.Simulate(box.Resolver.Resolve(profile).Draft)[^1].State.Tick);
        Assert.Equal(100, SimulationTests.Simulate(before.Draft)[^1].State.Tick);
    }

    [Theory]
    [InlineData("a/aux.json")]
    [InlineData("con/pal.json")]
    [InlineData("palettes/lpt9.json")]
    [InlineData("/etc/my.json")]
    [InlineData("sub/folder/name.json")]
    [InlineData("c:/bad.json")]
    [InlineData("dir\\name.json")]
    [InlineData("dir/UPPER.json")]
    public void PathsArePortable(string invalid)
    {
        using var box = new Sandbox();
        box.CopyPacks();
        var path = box.At("mods/example.latebell/manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllBytes(path))!;
        manifest["content"]![1]!["file"] = invalid;
        File.WriteAllText(path, manifest.ToJsonString());
        Assert.Equal("PATH", Assert.Throws<ValidationError>(() => box.Resolver.Resolve(box.Profile())).Code);
    }

    [Fact]
    public void AliasedDataAndParentDirectoriesAreRejected()
    {
        if (OperatingSystem.IsWindows()) return; // The default Windows test account may lack link privileges.
        using var box = new Sandbox();
        box.CopyPacks();
        var path = box.At("mods/example.latebell/palettes/orchid.json");
        var target = box.At("target.json");
        File.Move(path, target);
        File.CreateSymbolicLink(path, target);
        Assert.Equal("PATH", Assert.Throws<ValidationError>(() => box.Resolver.Resolve(box.Profile())).Code);
        Directory.CreateSymbolicLink(box.At("other"), box.At("mods"));
        var alias = new PackResolver(box.At("other"));
        Assert.Equal("PATH", Assert.Throws<ValidationError>(() => alias.Resolve(box.Profile("boundary"))).Code);
    }

    [Fact]
    public void BadUnselectedAndShadowBaseDoNotBreakInstalledBase()
    {
        using var box = new Sandbox();
        box.CopyPacks();
        File.WriteAllText(box.At("mods/pf.base/manifest.json"), "{}");
        File.WriteAllText(box.At("mods/example.latebell/manifest.json"), "damaged");
        var installed = new PackResolver(box.At("mods"), Sandbox.Input("content/mods"));
        Assert.Contains(installed.Inspect(), p => p.Error == "RESERVED");
        Assert.Contains(installed.Inspect(), p => p.Error == "BAD_SHAPE");
        var selected = installed.Resolve(box.Profile("boundary"));
        Assert.Equal("pf.base", Assert.Single(selected.Lock.Packs).Id);
        Assert.Equal("BAD_SHAPE", Assert.Throws<ValidationError>(() => installed.Resolve(box.Profile())).Code);
    }

    [Theory]
    [InlineData("{\"teamA\":\"#777777\",\"teamB\":\"#777777\",\"marker\":\"#000000\",\"script\":1}")]
    [InlineData("{\"teamA\":\"#ff00ff\",\"teamB\":\"#777777\",\"marker\":\"#abceff\",\"marker\":\"#000000\"}")]
    [InlineData("{\"teamA\":\"#777777\",\"teamB\":\"#777777\",\"marker\":\"red\"}")]
    [InlineData("{\"teamA\":\"#777777\",\"teamB\":\"#777777\",\"marker\":\"#000000\"}{}")]
    public void StrictJsonAndPalette(string value)
    {
        using var box = new Sandbox();
        box.CopyPacks();
        var path = box.At("mods/example.latebell/palettes/orchid.json");
        File.WriteAllText(path, value);
        Assert.Throws<ValidationError>(() => box.Resolver.Resolve(box.Profile()));
        File.WriteAllText(path, "{\"teamA\":\"#777777\",\"teamB\":\"#777777\",\"marker\":\"#000000\"}", Encoding.UTF8);
        Assert.Throws<ValidationError>(() => box.Resolver.Resolve(box.Profile()));
    }

    [Fact]
    public void SmallestCurrentlyReadyIdWinsEvenAgainstAnEarlierCandidate()
    {
        using var box = new Sandbox();
        box.CopyPacks();
        foreach (var id in new[] { "z.last", "a.first", "m.middle" })
        {
            var root = box.At($"mods/{id}");
            Sandbox.Copy(box.At("mods/example.latebell"), root);
            var path = Path.Combine(root, "manifest.json");
            string input = File.ReadAllText(path).Replace("example.latebell", id);
            if (id == "a.first") input = input.Replace("pf.base", "m.middle");
            File.WriteAllText(path, input);
        }
        var profile = box.Profile() with
        {
            Enabled = [new("z.last", "1.0.0"), new("a.first", "1.0.0")],
            Scenario = "a.first:late-bell", Palette = "m.middle:orchid"
        };
        var packs = box.Resolver.Resolve(profile).Lock.Packs;
        Assert.Equal(["pf.base", "m.middle", "a.first", "z.last"], packs.Select(p => p.Id));
    }
}
