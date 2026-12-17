using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Parallax.Adapters;
using Parallax.Core.Operations;

namespace Parallax.Tests;

public sealed class OperationV2StoreTests
{
    private static readonly PlannerEntry Placement =
        new(0, 0, "placement", "ollama", new string('a', 64), "ok", "0,0,0,0", 10, 4);
    private static readonly PlannerEntry Support =
        new(300, 1, "phase", "openai", new string('b', 64), "ok", "support", 80, 5);

    private static Operation WithPlans()
    {
        var game = new Operation(Formation.StressV2(8));
        game.RecordPlan(Placement);
        game.RunTo(300);
        game.RecordPlan(Support with { Team = 0, Reason = "timeout", Choice = "keep" });
        game.SetPolicy(1, true);
        game.RecordPlan(Support);
        return game;
    }

    private static JsonNode Read(ZipArchive archive, string file)
    {
        using var input = archive.GetEntry(file)!.Open();
        return JsonNode.Parse(input)!;
    }

    private static string Replace(ZipArchive archive, string file, JsonNode value)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(value);
        archive.GetEntry(file)!.Delete();
        using var output = archive.CreateEntry(file).Open();
        output.Write(data);
        return JsonData.Digest(data);
    }

    [Theory]
    [InlineData(299)]
    [InlineData(300)]
    [InlineData(301)]
    public void RewindIncludesCommittedRepliesAndOnlyTheirPendingCommand(int tick)
    {
        using var box = new Sandbox();
        var source = WithPlans();
        source.RunTo(405);
        source.Seek(tick);
        string path = box.At("phase.pfop");
        OpStore.Save(path, source);
        using (var zip = ZipFile.OpenRead(path))
        {
            var header = Read(zip, "match.json");
            Assert.Equal(2, (int)header["format"]!);
            Assert.Equal("operation-v2", (string?)header["ruleset"]);
        }
        var restored = OpStore.Load(path);
        Assert.Equal(source.Digest(), restored.Digest());
        Assert.Equal(source.Plans.Where(p => p.Tick <= tick), restored.Plans);
        Assert.Equal(source.Directives.Where(d => d.Tick <= tick + 1), restored.Directives);
        if (tick == 299)
        {
            Assert.Equal(Placement, Assert.Single(restored.Plans));
            Assert.Empty(restored.Directives);
        }
        else
        {
            Assert.Equal(Support, restored.Plans.Last());
            Assert.Equal(301, Assert.Single(restored.Directives).Tick);
            restored.RunTo(405);
            source.RunTo(405);
            Assert.Equal(source.Digest(), restored.Digest());
        }
    }

    [Fact]
    public void BranchBeforePhaseHasNoLaterModelCalls()
    {
        using var box = new Sandbox();
        var source = WithPlans();
        source.RunTo(450);
        OpStore.Save(box.At("parent.pfop"), source);
        var parent = OpStore.Load(box.At("parent.pfop"));
        parent.Seek(155);
        var child = parent.Fork();
        child.SetPolicy(0, true);
        child.RunTo(450);
        OpStore.Save(box.At("branch.pfop"), child);
        var loaded = OpStore.Load(box.At("branch.pfop"));
        Assert.Equal(Placement, Assert.Single(loaded.Plans));
        Assert.Equal(new Directive(156, 0, true), Assert.Single(loaded.Directives));
        Assert.Equal(source.Plans, OpStore.Load(box.At("parent.pfop")).Plans);
    }

    [Fact]
    public void IndependentObjectTimelineReproducesAndRejectsEdits()
    {
        using var box = new Sandbox();
        var game = new Operation(Formation.StandardV2());
        while (game.Tick < 1800 && game.Winner < 0)
        {
            game.Step();
            if (game.ObjectEvents.Count != 0 && game.View().Objects.Length != 0) break;
        }
        Assert.NotEmpty(game.ObjectEvents);
        var atSave = game.View();
        Assert.NotEmpty(atSave.Objects);
        int firstTick = game.ObjectEvents[0].Tick;
        string path = box.At("live.pfop");
        OpStore.Save(path, game);
        var replay = OpStore.Load(path);
        Assert.Equal(atSave.Objects, replay.View().Objects);
        Assert.Equal(game.ObjectEvents, replay.ObjectEvents);
        game.RunTo(game.Tick + 320);
        replay.RunTo(game.Tick);
        Assert.Equal(game.Digest(), replay.Digest());
        Assert.Equal(game.ObjectEvents, replay.ObjectEvents);

        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            string name = $"events/{firstTick / 300 * 300:D5}.json";
            var block = Read(zip, name);
            block["objects"]![0]!["actor"] = -999;
            Replace(zip, name, block);
        }
        Assert.Throws<ArgumentException>(() => OpStore.Load(path));
    }

    [Fact]
    public void V1KeepsItsBareArrayJournalsAndCannotUseV2Scenario()
    {
        using var box = new Sandbox();
        string path = box.At("v1.pfop");
        var game = new Operation(Formation.Stress(8));
        game.RunTo(300);
        OpStore.Save(path, game);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var header = Read(zip, "match.json");
            Assert.Equal(1, (int)header["format"]!);
            Assert.IsType<JsonArray>(Read(zip, "events/00300.json"));
            Assert.IsType<JsonArray>(Read(zip, "directives.json"));
            var scenario = Read(zip, "scenario.json");
            scenario["ruleset"] = "operation-v2";
            header["scenarioHash"] = Replace(zip, "scenario.json", scenario);
            Replace(zip, "match.json", header);
        }
        Assert.Throws<ArgumentException>(() => OpStore.Load(path));
    }

    [Theory]
    [InlineData("format")]
    [InlineData("ruleset")]
    [InlineData("model")]
    [InlineData("unknown")]
    [InlineData("duplicate")]
    [InlineData("invalidLayout")]
    [InlineData("mismatchedPolicy")]
    [InlineData("badFallback")]
    [InlineData("future")]
    [InlineData("hash")]
    public void TamperedPlannerEntriesCannotBypassValidation(string mutation)
    {
        using var box = new Sandbox();
        string path = box.At("bad-plan.pfop");
        OpStore.Save(path, WithPlans());
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var header = Read(zip, "match.json");
            var commands = Read(zip, "directives.json");
            var plans = commands["plans"]!.AsArray();
            switch (mutation)
            {
                case "format": header["format"] = 1; break;
                case "ruleset": header["ruleset"] = "operation-v1"; break;
                case "model": plans[0]!["modelId"] = "plain-model-name"; break;
                case "unknown": plans[0]!["provider"] = "unknown"; break;
                case "duplicate": plans[2] = plans[1]!.DeepClone(); break;
                case "invalidLayout": plans[0]!["choice"] = "0,0,0,8"; break;
                case "mismatchedPolicy": plans[2]!["choice"] = "normal"; break;
                case "badFallback": plans[2]!["reason"] = "timeout"; break;
                case "future": plans[2]!["tick"] = 310; break;
                case "hash": plans[2]!["inputTokens"] = 9000; break;
            }
            string hash = Replace(zip, "directives.json", commands);
            if (mutation != "hash") header["directivesHash"] = hash;
            Replace(zip, "match.json", header);
        }
        Assert.Throws<ArgumentException>(() => OpStore.Load(path));
    }
}
