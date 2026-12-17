using System.Text.Json.Nodes;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App.Fields;
using Parallax.App.Planning;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public sealed class PhaseArchiveTests
{
    private const string Inputs = "inputs.ndjson";
    private const string Snapshot = "snapshots/000010.json";
    private static string Archive(Sandbox box) => box.At("match");
    private static string PathOf(Sandbox box, string file) => Path.Combine(Archive(box), file);
    private static string Hash(SurveyState state) => JsonData.Digest(JsonData.Write(state));

    private static FieldContent Content(Sandbox box, string controller, bool schedule = true)
    {
        var library = new FieldLibrary(Sandbox.Input("content"), box.At("user"));
        var s = FieldGenerator.Empty(12, 12);
        return library.BuiltIn("ground").Edit(s with
        {
            TimeLimitSeconds = 4,
            PhaseTimesSeconds = schedule ? [1, 2, 4] : [],
            Teams = [.. s.Teams.Select(t => t with { Phase = controller })],
            ScoreRule = new(1, 4, 99, "share"),
            Roster = [new("A1", "A", "rover", new(1, 1, 1), true, 0, 11),
                new("B1", "B", "rover", new(10, 1, 1), true, 17)],
            Tasks = [new("public", "collect", "ground", 7, 1, 0),
                new("regular", "collect", "ground", 2, 1, 11),
                new("extra", "bonus", "ground", 2, 1, 11)]
        });
    }

    private static FieldSession Record(Sandbox box)
    {
        var session = new FieldSession(Content(box, "manual"));
        var store = new FieldRecording(Archive(box), session);
        // At tick 10, B has yet to receive the original task. The new policy applies at 11.
        session.Finish();
        foreach (string? answer in new string?[] { "bonus", null, "keep", "score" })
        {
            var question = Assert.IsType<PhaseQuestion>(session.Question);
            session.AnswerManual(question, answer);
            if (session.Question == null) session.Finish();
        }
        Assert.Equal(40, session.Tick);
        Assert.Equal(2, session.Inputs.Count);
        store.Commit();
        return session;
    }

    private static JsonNode Parse(Sandbox box, string file)
    {
        var bytes = File.ReadAllBytes(PathOf(box, file));
        var node = JsonNode.Parse(bytes)!;
        Assert.Equal(bytes, JsonData.Write(node));
        return node;
    }

    // Update the test header digest so verification reaches the semantic checks.
    private static void Replace(Sandbox box, string file, byte[] bytes)
    {
        var header = Parse(box, "match.json");
        string path = PathOf(box, file);
        Assert.Equal(JsonData.Digest(File.ReadAllBytes(path)), (string?)header["files"]![file]);
        File.WriteAllBytes(path, bytes);
        header["files"]![file] = JsonData.Digest(bytes);
        File.WriteAllBytes(PathOf(box, "match.json"), JsonData.Write(header));
    }

    private static ReplayError Reject(Sandbox box, string target, long? tick = null)
    {
        var error = Assert.Throws<ReplayError>(() => FieldRecording.Verify(Archive(box)));
        Assert.Equal(target, error.Target);
        if (tick != null) Assert.Equal(tick, error.Tick);
        return error;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(40)]
    public void MalformedCheckReportsItsOwnFileAndExpectedTick(int tick)
    {
        using var box = new Sandbox();
        Record(box);
        const string checks = "checks.ndjson";
        var rows = File.ReadAllLines(PathOf(box, checks));
        rows[tick / 10] = JsonData.Text(new { tick }); // Missing SHA-256, with a valid enclosing digest.
        Replace(box, checks, System.Text.Encoding.UTF8.GetBytes(string.Join('\n', rows) + "\n"));
        Assert.Equal("malformed row", Reject(box, checks, tick).Actual);
    }

    [Fact]
    public void StoredDecisionPrecedesItsApplicationAndPendingDeliverySurvivesVerification()
    {
        using var box = new Sandbox();
        var game = Record(box);
        Assert.Equal(3, (int)Parse(box, "match.json")["formatVersion"]!);
        var atTen = JsonData.Read<FieldCheckpoint>(File.ReadAllBytes(PathOf(box, Snapshot)));
        Assert.Equal(0, atTen.InputCursor);
        Assert.Equal(1, atTen.NextPhaseIndex);
        Assert.Equal(20, atTen.NextPhaseTick);
        Assert.Equal(17, Assert.Single(atTen.State.Pending).Due);
        Assert.Equal(OutputFiles.Lines(game.Inputs), File.ReadAllBytes(PathOf(box, Inputs)));
        var verified = FieldRecording.Verify(Archive(box));
        Assert.Equal(JsonData.Write(game.Checkpoints), JsonData.Write(verified.Checkpoints));
        Assert.Equal(JsonData.Write(game.Inputs), JsonData.Write(verified.Inputs));
        Assert.Equal(Hash(game.State), Hash(verified.State));
        Assert.Equal(game.Result, verified.Result);
        Assert.Equal("bonus", verified.Inputs[1].Choices.Single(c => c.TeamId == "A").Applied);
        var replay = verified.Replay();
        replay.Seek(11);
        Assert.Equal(10, replay.RestoredTick);
        Assert.Equal(4, replay.State.Teams.Single(t => t.Id == "A").Score);
        Assert.Contains(replay.State.Pending, n => n.Due == 17 && n.Recipient == "B1");
        Assert.Null(replay.Question);
    }

    [Theory]
    [InlineData(Inputs)]
    [InlineData(Snapshot)]
    [InlineData("snapshots/000000.json")]
    [InlineData("result.json")]
    public void MissingPhysicalFileIsNotRegenerated(string file)
    {
        using var box = new Sandbox();
        Record(box);
        File.Move(PathOf(box, file), box.At("removed"));
        Assert.Equal("MISSING", Reject(box, "field-recording").Actual);
        Assert.False(File.Exists(PathOf(box, file)));
    }

    [Theory]
    [InlineData(Inputs)]
    [InlineData(Snapshot)]
    public void MissingHeaderHashEvenWithIntactFileIsRejected(string file)
    {
        using var box = new Sandbox();
        Record(box);
        var header = Parse(box, "match.json");
        Assert.True(header["files"]!.AsObject().Remove(file));
        File.WriteAllBytes(PathOf(box, "match.json"), JsonData.Write(header));
        Reject(box, file);
    }

    [Theory]
    [InlineData(Inputs)]
    [InlineData(Snapshot)]
    [InlineData("result.json")]
    public void ContentChangesAreCaughtBeforeParsingWhenHeaderIsUnchanged(string file)
    {
        using var box = new Sandbox();
        Record(box);
        string path = PathOf(box, file);
        string original = JsonData.Digest(File.ReadAllBytes(path));
        File.AppendAllText(path, " ");
        var error = Reject(box, file);
        Assert.Equal(original, error.Expected);
        Assert.Equal(JsonData.Digest(File.ReadAllBytes(path)), error.Actual);
    }

    [Theory]
    [InlineData("blank-line")]
    [InlineData("missing-lf")]
    [InlineData("too-many")]
    [InlineData("too-long")]
    public void ARehashedInputFileStillNeedsExactlyOneBoundedLinePerBatch(string defect)
    {
        using var box = new Sandbox();
        var game = Record(box);
        var bytes = OutputFiles.Lines(game.Inputs);
        byte[] corrupted = defect switch
        {
            "blank-line" => [.. bytes, (byte)'\n'],
            "missing-lf" => bytes[..^1],
            "too-many" => [.. bytes, .. bytes],
            "too-long" => [.. Enumerable.Repeat((byte)' ', 8193), .. bytes],
            _ => throw new ArgumentException(nameof(defect))
        };
        Replace(box, Inputs, corrupted);
        Reject(box, Inputs);
    }

    [Fact]
    public void SwappingTeamOrderWithinABatchPreservesItsMeaning()
    {
        using var box = new Sandbox();
        var game = Record(box);
        var reversed = game.Inputs.Select(p => p with { Choices = [.. p.Choices.Reverse()] });
        Replace(box, Inputs, OutputFiles.Lines(reversed));
        var verified = FieldRecording.Verify(Archive(box));
        Assert.Equal(Hash(game.State), Hash(verified.State));
        Assert.Equal(JsonData.Write(game.Inputs), JsonData.Write(verified.Inputs));
    }

    [Theory]
    [InlineData("empty", 10)]
    [InlineData("missing-second", 20)]
    [InlineData("repeated", 20)]
    [InlineData("reversed", 10)]
    [InlineData("terminal", 40)]
    [InlineData("phase-id", 10)]
    [InlineData("at-tick", 10)]
    [InlineData("apply-tick", 10)]
    [InlineData("missing-team", 10)]
    [InlineData("duplicate-team", 10)]
    [InlineData("unknown-team", 10)]
    [InlineData("wrong-source", 10)]
    [InlineData("unknown-choice", 10)]
    [InlineData("impossible-fallback", 10)]
    [InlineData("wrong-reason", 10)]
    [InlineData("wrong-applied", 10)]
    [InlineData("wrong-previous", 20)]
    public void InvalidInputWithMatchingOuterDigestNeverReachesTheBoard(string fault, long tick)
    {
        using var box = new Sandbox();
        var game = Record(box);
        var first = game.Inputs[0];
        var second = game.Inputs[1];
        var a = first.Choices[0];
        PhaseBatch Change(PhaseChoice choice) => first with { Choices = first.Choices.SetItem(0, choice) };
        PhaseBatch[] batches = fault switch
        {
            "empty" => [],
            "missing-second" => [first],
            "repeated" => [first, first],
            "reversed" => [second, first],
            "terminal" => [first, second, second with { PhaseId = "p3", AtTick = 40, ApplyTick = 41 }],
            "phase-id" => [first with { PhaseId = "other" }, second],
            "at-tick" => [first with { AtTick = 9 }, second],
            "apply-tick" => [first with { ApplyTick = 10 }, second],
            "missing-team" => [first with { Choices = [a] }, second],
            "duplicate-team" => [first with { Choices = [a, a] }, second],
            "unknown-team" => [Change(a with { TeamId = "C" }), second],
            "wrong-source" => [Change(a with { Source = "localLlm" }), second],
            "unknown-choice" => [Change(a with { Choice = "unknown" }), second],
            "impossible-fallback" => [Change(a with { Reason = "skip" }), second],
            "wrong-reason" => [Change(a with { Reason = "timeout", Choice = "keep", Applied = "score" }), second],
            "wrong-applied" => [Change(a with { Applied = "score" }), second],
            "wrong-previous" => [first, second with
            {
                Choices = second.Choices.SetItem(0, second.Choices[0] with { Applied = "score" })
            }],
            _ => throw new ArgumentException(nameof(fault))
        };
        Replace(box, Inputs, OutputFiles.Lines(batches));
        var error = Reject(box, Inputs, tick);
        Assert.Contains(error.Actual, new[] { "PHASE_INPUT", "PHASE_ANSWER" });
    }

    [Fact]
    public void AValidButDifferentDecisionDivergesAtTheFirstSubsequentStateCheck()
    {
        using var box = new Sandbox();
        var batches = Record(box).Inputs.ToArray();
        var first = batches[0];
        batches[0] = first with
        {
            Choices = first.Choices.SetItem(0, first.Choices[0] with { Choice = "score", Applied = "score" })
        };
        Replace(box, Inputs, OutputFiles.Lines(batches));
        var mismatch = Reject(box, "checks.ndjson", 20);
        Assert.NotEqual(mismatch.Expected, mismatch.Actual);
    }

    [Theory]
    [InlineData("state-tick")]
    [InlineData("next-phase")]
    [InlineData("next-index")]
    [InlineData("cursor")]
    [InlineData("event-count")]
    [InlineData("terrain")]
    [InlineData("match")]
    [InlineData("random")]
    [InlineData("pending")]
    [InlineData("due")]
    [InlineData("sequence")]
    [InlineData("policy")]
    public void RehashedSnapshotMustMatchACleanRunIncludingItsCursors(string fault)
    {
        using var box = new Sandbox();
        Record(box);
        var original = File.ReadAllBytes(PathOf(box, Snapshot));
        var point = JsonData.Read<FieldCheckpoint>(original);
        Assert.Equal(original, JsonData.Write(point));
        var state = point.State;
        var pending = Assert.Single(state.Pending);
        var altered = fault switch
        {
            "state-tick" => point with { State = state with { Tick = 11 } },
            "next-phase" => point with { NextPhaseTick = 40 },
            "next-index" => point with { NextPhaseIndex = 0 },
            "cursor" => point with { InputCursor = 1 },
            "event-count" => point with { EventCount = point.EventCount + 1 },
            "terrain" => point with { TerrainSeed = point.TerrainSeed + 1 },
            "match" => point with { MatchSeed = point.MatchSeed + 1 },
            "random" => point with { RandomDraws = 1 },
            "pending" => point with { State = state with { Pending = [] } },
            "due" => point with { State = state with { Pending = [pending with { Due = pending.Due + 1 }] } },
            "sequence" => point with { State = state with { NextSequence = state.NextSequence + 1 } },
            "policy" => point with { State = state with
            {
                Teams = state.Teams.SetItem(0, state.Teams[0] with { Policy = "bonus" })
            }},
            _ => throw new ArgumentException(nameof(fault))
        };
        Replace(box, Snapshot, JsonData.Write(altered));
        var mismatch = Reject(box, Snapshot, 10);
        Assert.NotEqual(mismatch.Expected, mismatch.Actual);
    }

    [Theory]
    [InlineData("rank")]
    [InlineData("score")]
    [InlineData("applied")]
    [InlineData("winner")]
    public void ResultIncludesRankingAndAppliedPolicyHistory(string fault)
    {
        using var box = new Sandbox();
        Record(box);
        var result = Parse(box, "result.json");
        if (fault == "applied") result["policies"]![0]!["choices"]![0]!["applied"] = "score";
        else if (fault == "winner") result["winner"] = "absent";
        else result["teams"]![0]![fault] = 999;
        Replace(box, "result.json", JsonData.Write(result));
        Reject(box, "result.json", 40);
    }

    [Fact]
    public void ReassigningAnEventSequenceIsRejectedEvenWhenItsOuterDigestMatches()
    {
        using var box = new Sandbox();
        var events = Record(box).Events.ToArray();
        events[1] = events[1] with { Sequence = events[0].Sequence };
        Replace(box, "events.ndjson", OutputFiles.Lines(events));
        Reject(box, "events.ndjson");
    }

    // Independent v2 encoder: no checkpoint files, no decision batches and no result.policies.
    // Both historical releases advanced SurveyBoard directly without applying external inputs.
    private static SurveyState EncodeVersionTwo(Sandbox box, string build, FieldContent content)
    {
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        void Put(string name, byte[] bytes)
        {
            OutputFiles.WriteNew(PathOf(box, name), bytes);
            files.Add(name, JsonData.Digest(bytes));
        }
        var matchId = Guid.NewGuid();
        var scenario = content.Draft;
        foreach (var (key, bytes) in content.Files)
            Put("content/" + key, bytes.ToArray());
        Put("mods.lock.json", JsonData.Write(content.Lock));
        Put(Inputs, []);
        var initial = SurveyBoard.Initial(scenario);
        var state = initial.State;
        Put("initial.json", JsonData.Write(new { scenario, state }));
        var events = initial.Events.ToList();
        List<object> checks = [new { state.Tick, sha256 = Hash(state) }];
        while (state.Result == null)
        {
            var frame = SurveyBoard.Step(scenario, state);
            state = frame.State;
            events.AddRange(frame.Events);
            if (state.Tick % 10 == 0 || state.Result != null)
                checks.Add(new { state.Tick, sha256 = Hash(state) });
        }
        Put("events.ndjson", OutputFiles.Lines(events));
        Put("checks.ndjson", OutputFiles.Lines(checks));
        var end = state.Result;
        Put("result.json", JsonData.Write(new
        {
            matchId, end.Tick, end.Reason, end.Winner,
            teams = state.Teams.Select(team => new
            {
                team.Id, team.Score, team.Policy, rank = state.Teams.Count(t => t.Score > team.Score) + 1
            })
        }));
        OutputFiles.WriteNew(PathOf(box, "match.json"), JsonData.Write(new
        {
            formatVersion = 2, build, ruleset = FieldScenario.Rule, matchId, parentId = (Guid?)null, files
        }));
        return state;
    }

    [Theory]
    [InlineData("pf-0.2.0-p1.1", false)]
    [InlineData("pf-0.2.0-p2.1", false)]
    [InlineData("pf-0.2.0-p2.1", true)]
    public void OriginalV2LayoutPlaysWithoutRewritingOrAddingSnapshots(string build, bool schedule)
    {
        using var box = new Sandbox();
        var expected = EncodeVersionTwo(box, build, Content(box, "keep", schedule));
        string[] Fingerprint() => [.. Directory.GetFiles(Archive(box), "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).Select(p => p + "/" + JsonData.Digest(File.ReadAllBytes(p)))];
        var before = Fingerprint();
        var loaded = FieldRecording.Verify(Archive(box));
        Assert.Equal(Hash(expected), Hash(loaded.State));
        Assert.Equal(expected.Result, loaded.Result);
        Assert.False(Directory.Exists(PathOf(box, "snapshots")));
        Assert.Empty(File.ReadAllBytes(PathOf(box, Inputs)));
        Assert.Equal(before, Fingerprint());
    }

    [Fact]
    public void VersionTwoCannotIntroduceExternalInputs()
    {
        using var box = new Sandbox();
        EncodeVersionTwo(box, Product.EditorBuild, Content(box, "keep"));
        Replace(box, Inputs, OutputFiles.Lines(new[] { new PhaseBatch("p1", 10, 11, []) }));
        Reject(box, Inputs);
    }

    [Theory]
    [InlineData(2, Product.Build)]
    [InlineData(3, Product.EditorBuild)]
    [InlineData(3, Product.SurveyBuild)]
    [InlineData(4, Product.Build)]
    public void UnsupportedBuildAndFormatPairsFailBeforeReadingDecisions(int version, string build)
    {
        using var box = new Sandbox();
        Record(box);
        var header = Parse(box, "match.json");
        header["formatVersion"] = version;
        header["build"] = build;
        File.WriteAllBytes(PathOf(box, "match.json"), JsonData.Write(header));
        Reject(box, "compatibility");
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("localLlm")]
    public void VersionTwoCannotAskForInteractiveDecisions(string source)
    {
        using var box = new Sandbox();
        EncodeVersionTwo(box, Product.EditorBuild, Content(box, source));
        Reject(box, "compatibility");
    }
}
