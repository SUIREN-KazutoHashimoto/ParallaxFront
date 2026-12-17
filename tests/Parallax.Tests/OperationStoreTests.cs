using System.IO.Compression;
using System.Text.Json.Nodes;
using Parallax.Adapters;
using Parallax.Core.Operations;

namespace Parallax.Tests;

public class OperationStoreTests
{
    [Fact]
    public void ScenarioIsPortableAndDoesNotOverwrite()
    {
        using var box = new Sandbox();
        string path = box.At("templates/example.json");
        var source = Formation.Standard(88);
        OpStore.SaveScenario(path, source);
        Assert.Throws<IOException>(() => OpStore.SaveScenario(path, source with { Seed = 89 }));
        var copy = OpStore.LoadScenario(path);
        Assert.Equal(88, copy.Seed);
        Assert.Equal(1872, copy.Roster.Length);
        Assert.Equal(JsonData.Digest(JsonData.Write(source)), JsonData.Digest(JsonData.Write(copy)));
        var json = JsonNode.Parse(File.ReadAllBytes(path))!;
        Assert.Equal("Infantry", (string?)json["roster"]![0]!["kind"]);
        json["budget"] = 1;
        File.WriteAllText(path, json.ToJsonString());
        Assert.Throws<ArgumentException>(() => OpStore.LoadScenario(path));
        Assert.Throws<ArgumentException>(() => OpStore.SaveScenario(box.At("bad.json"), source with { Budget = 1 }));
        Assert.False(File.Exists(box.At("bad.json")));
        Assert.Single(Directory.EnumerateFiles(box.At("templates")));
    }

    [Theory]
    [InlineData("infantry")]
    [InlineData("0")]
    [InlineData("Infantry,Tank")]
    public void TemplateKindMustBeAnExactName(string kind)
    {
        using var box = new Sandbox();
        string path = box.At("invalid.json");
        OpStore.SaveScenario(path, Formation.Stress(2));
        var text = File.ReadAllText(path);
        File.WriteAllText(path, text.Replace("Infantry", kind));
        Assert.Throws<ArgumentException>(() => OpStore.LoadScenario(path));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(299)]
    [InlineData(300)]
    [InlineData(607)]
    public void MidgameAndJournalBoundaryAreReproducible(int tick)
    {
        using var box = new Sandbox();
        string path = box.At("trial.pfop");
        var source = new Operation(Formation.Stress(12));
        source.SetPolicy(0, true);
        source.RunTo(tick);
        OpStore.Save(path, source);
        Assert.Throws<IOException>(() => OpStore.Save(path, source));
        var game = OpStore.Load(path);
        Assert.Equal(source.Tick, game.Tick);
        Assert.Equal(source.Digest(), game.Digest());
        Assert.Equal(source.Directives, game.Directives);
        Assert.Equal(source.Events, game.Events);
        source.RunTo(tick + 10);
        game.RunTo(tick + 10);
        Assert.Equal(source.Digest(), game.Digest());
    }

    [Fact]
    public void BranchedPolicyAfterRewindIsPortable()
    {
        using var box = new Sandbox();
        var parent = new Operation(Formation.Stress(16));
        parent.RunTo(305);
        parent.SetPolicy(1, true);
        parent.RunTo(680);
        OpStore.Save(box.At("parent.pfop"), parent);
        var input = OpStore.Load(box.At("parent.pfop"));
        input.Seek(203);
        OpStore.Save(box.At("paused.pfop"), input);
        var paused = OpStore.Load(box.At("paused.pfop"));
        Assert.Equal(203, paused.Tick);
        Assert.Empty(paused.Directives);
        var child = input.Fork();
        child.SetPolicy(0, true);
        child.RunTo(650);
        OpStore.Save(box.At("child.pfop"), child);
        var read = OpStore.Load(box.At("child.pfop"));
        Assert.Equal(child.Digest(), read.Digest());
        Assert.Equal(0, Assert.Single(read.Directives).Team);
        Assert.Equal(parent.Digest(), OpStore.Load(box.At("parent.pfop")).Digest());
    }

    [Theory]
    [InlineData("events/00000.json")]
    [InlineData("directives.json")]
    [InlineData("scenario.json")]
    [InlineData("match.json")]
    [InlineData("additional.json")]
    public void EditedArchiveIsRejected(string name)
    {
        using var box = new Sandbox();
        string path = box.At("edited.pfop");
        var game = new Operation(Formation.Stress(8));
        game.RunTo(320);
        game.SetPolicy(1, true);
        game.RunTo(325);
        OpStore.Save(path, game);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry(name);
            string data = "[ ]";
            if (name == "match.json")
            {
                using var source = entry!.Open();
                var header = JsonNode.Parse(source)!;
                header["checkpoints"]!["300"] = new string('f', 64);
                data = header.ToJsonString();
            }
            entry?.Delete();
            using var stream = new StreamWriter(zip.CreateEntry(name).Open());
            stream.Write(data);
        }
        Assert.Throws<ArgumentException>(() => OpStore.Load(path));
    }
}
