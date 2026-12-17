using System.Text.Json.Nodes;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;

namespace Parallax.Tests.Fields;

public sealed class FieldModelArchiveTests
{
    private const string Calls = "model-calls.json";
    private static readonly string Cloud = new('a', 64);
    private static readonly string Local = new('b', 64);
    private static readonly FieldModelCall Placement = new("A", "placement", "openai", Cloud, 0, "ok", 32, 7, true);

    private static FieldSession Game(Sandbox box)
    {
        var library = new FieldLibrary(Sandbox.Input("content"), box.At("user"));
        var draft = FieldGenerator.Empty(12, 12);
        return new(library.BuiltIn("ground").Edit(draft with
        {
            TimeLimitSeconds = 4,
            PhaseTimesSeconds = [1, 2, 4],
            Teams = [.. draft.Teams.Select(t => t with { Phase = "localLlm", Placement = "localLlm" })],
            ScoreRule = new(1, 4, 99, "share"),
            Roster = [new("A1", "A", "rover", new(1, 1, 1), true, 0, 11),
                new("B1", "B", "rover", new(10, 1, 1), true, 17)],
            Tasks = [new("public", "collect", "ground", 7, 1, 0),
                new("regular", "collect", "ground", 2, 1, 11),
                new("extra", "bonus", "ground", 2, 1, 11)]
        }));
    }

    private static FieldSession Record(Sandbox box)
    {
        var game = Game(box);
        var writer = new FieldRecording(box.At("match"), game);
        game.RecordModelCall(Placement);
        game.Finish();
        while (game.Question is { } question)
        {
            if (question.View.TeamId == "A")
            {
                game.RecordModelCall(new("A", "phase", "ollama", Local, game.Tick, "ok", 14, 3, true));
                game.AnswerModel(question, new("bonus", "ok"));
            }
            else game.AnswerModel(question, new("keep", "invalid"));
            if (game.Question == null) game.Finish();
        }
        // Unattended hosts also attach usage after the match has completed.
        foreach (var batch in game.Inputs)
            game.RecordModelCall(new("B", "phase", "openai", Cloud, batch.AtTick, "limit", 0, 0, false));
        writer.Commit();
        return game;
    }

    [Theory]
    [InlineData(Product.Build)]
    [InlineData("pf-0.6.0-p8.1")]
    public void MixedUsageIsReadOnlyOnReplayAndFollowsOnlyInheritedDecisionsOnFork(string build)
    {
        using var box = new Sandbox();
        var original = Record(box);
        var manifest = box.At("match/match.json");
        var header = JsonNode.Parse(File.ReadAllBytes(manifest))!;
        Assert.Equal(Product.Build, header["build"]!.GetValue<string>());
        header["build"] = build;
        File.WriteAllBytes(manifest, JsonData.Write(header));
        var replay = FieldRecording.Verify(box.At("match")).Replay();
        replay.Seek(original.Tick);
        Assert.Null(replay.Question);
        Assert.Equal(original.Result, replay.Result);
        Assert.Equal(original.ModelCalls.ToArray(), replay.ModelCalls.ToArray());
        Assert.Throws<ValidationError>(() => replay.RecordModelCall(Placement));
        FieldRecording.Branch(replay, 10, "A", "score", box.At("fork"));
        var fork = FieldRecording.Verify(box.At("fork"));
        Assert.Equal(original.ModelCalls.Where(c => c.Tick != 10 || c.TeamId != "A").ToArray(), fork.ModelCalls.ToArray());
        Assert.Equal("branch", fork.Inputs[0].Choices.Single(c => c.TeamId == "A").Source);
    }

    [Fact]
    public void EarlierRecordingsWithoutUsageStillReplayAndBranchOffline()
    {
        using var box = new Sandbox();
        var game = Game(box);
        game.Finish();
        while (game.Question is { } question)
        {
            game.AnswerModel(question, new("keep", "ok"));
            if (game.Question == null) game.Finish();
        }
        string folder = box.At("legacy");
        FieldRecording.SaveFinished(folder, game);
        Assert.False(File.Exists(Path.Combine(folder, Calls)));
        var manifest = Path.Combine(folder, "match.json");
        var header = JsonNode.Parse(File.ReadAllBytes(manifest))!;
        header["build"] = Product.OperationBuild;
        File.WriteAllBytes(manifest, JsonData.Write(header));
        var parent = FieldRecording.Verify(folder);
        Assert.Equal(game.Result, parent.Result);
        Assert.Empty(parent.ModelCalls);
        var child = FieldRecording.Branch(parent, 10, "A", "score", box.At("branch"));
        Assert.Empty(child.ModelCalls);
    }

    [Fact]
    public void UntrustedMetadataCannotAddFreeTextOrDuplicateAnAnswer()
    {
        using var box = new Sandbox();
        var game = Game(box);
        foreach (var bad in new[]
        {
            Placement with { TeamId = "unknown" }, Placement with { ModelId = "model-name" },
            Placement with { Provider = "endpoint" }, Placement with { Reason = "message" },
            Placement with { Purpose = "other" }, Placement with { Tick = 1 },
            Placement with { InputTokens = -1 }, Placement with { Sent = false }
        }) Assert.Throws<ValidationError>(() => game.RecordModelCall(bad));
        game.RecordModelCall(Placement);
        Assert.Throws<ValidationError>(() => game.RecordModelCall(Placement));
        Assert.Equal(Placement, Assert.Single(game.ModelCalls));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CorruptUsageIsRejectedEvenWithUpdatedDigest(bool updateDigest)
    {
        using var box = new Sandbox();
        Record(box);
        string path = Path.Combine(box.At("match"), Calls);
        var data = JsonNode.Parse(File.ReadAllBytes(path))!;
        data[0]!["provider"] = "unsupported";
        var bytes = JsonData.Write(data);
        File.WriteAllBytes(path, bytes);
        if (updateDigest)
        {
            var manifest = Path.Combine(box.At("match"), "match.json");
            var header = JsonNode.Parse(File.ReadAllBytes(manifest))!;
            header["files"]![Calls] = JsonData.Digest(bytes);
            File.WriteAllBytes(manifest, JsonData.Write(header));
        }
        var error = Assert.Throws<ReplayError>(() => FieldRecording.Verify(box.At("match")));
        Assert.Equal(Calls, error.Target);
        Assert.Equal(updateDigest ? "MODEL_CALL" : JsonData.Digest(bytes), error.Actual);
    }
}
