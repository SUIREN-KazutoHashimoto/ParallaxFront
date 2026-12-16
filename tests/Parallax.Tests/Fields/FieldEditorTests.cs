using Parallax.Adapters;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public sealed class FieldEditorTests
{
    private static FieldEditor Empty() => new(FieldGenerator.Empty(15, 12));

    private static FieldEditor Ready()
    {
        var editor = Empty();
        editor.PutUnit(new("one", "A", "rover", new(1, 1, 2), true, 0));
        editor.PutUnit(new("two", "B", "rover", new(9, 1, 2), false, 5));
        editor.PutTask(new("ridge", "collect", "ground", 2, 2, 0));
        Assert.True(editor.CanPlay);
        return editor;
    }

    [Fact]
    public void ManualScenarioFromBlankGridSurvivesReloadAndFinishesWithoutPlacementProvider()
    {
        var e = Empty();
        Assert.False(e.CanPlay);
        Assert.Contains(e.Issues, x => x.Path == "$.tasks" && x.Code == "EMPTY");
        var initial = e.Draft;
        byte[] before = JsonData.Write(initial);
        e.WaterLevel(-1);
        e.Paint("water", [(11, 8)], 4, 2);
        e.Paint("airOff", [(2, 1)]);
        e.Paint("groundOff", [(4, 7)]);
        e.PutTeam(initial.Teams[1] with { Name = "青組", Color = "#2244AA" });
        e.PutUnit(new("west", "A", "rover", new(1, 1, 1), true, 0));
        e.PutUnit(new("east", "B", "rover", new(8, 1, 1), true, 0));
        e.PutTask(new("flag", "collect", "ground", 2, 1, 0));
        e.Apply("設定", e.Draft with
        {
            ScenarioId = "coast", Environment = new(19, "haze"), TimeLimitSeconds = 4,
            ScoreRule = new(2, 3, 2, "first")
        });
        Assert.True(e.CanPlay);
        Assert.Equal(before, JsonData.Write(initial));
        byte[] saved = JsonData.Write(e.Draft);
        var reopened = new FieldEditor(JsonData.Read<FieldScenario>(saved));
        Assert.Equal(saved, JsonData.Write(reopened.Draft));
        Assert.False(reopened.CanUndo);
        Assert.True(reopened.CanPlay);
        var scenario = reopened.Draft;
        Assert.Equal(initial.Generation, scenario.Generation);
        Assert.Equal(-5, scenario.Map.Heights[8 * 15 + 11]);
        Assert.False(scenario.Regions.Air[17]);
        Assert.False(scenario.Regions.Ground[109]);
        Assert.All(scenario.Teams, t => Assert.Equal("manual", t.Placement));
        var state = SurveyBoard.Initial(scenario).State;
        while (state.Result == null && state.Tick < scenario.TimeLimitSeconds * FieldScenario.TickHz)
            state = SurveyBoard.Step(scenario, state).State;
        Assert.Equal("A", state.Result?.Winner);
        Assert.Equal("score", state.Result?.Reason);
    }

    [Fact]
    public void GeneratedSourceRemainsUnchangedWhenEditingAndLoadingAnUnfinishedCopy()
    {
        var original = FieldGenerator.Generate(FieldGenerator.Default("integrated"));
        byte[] source = JsonData.Write(original);
        var e = new FieldEditor(original);
        var rover = original.Roster.First(x => x.Type == "rover");
        e.Paint("water", [(rover.Position.X, rover.Position.Z)], 3);
        Assert.False(e.CanPlay);
        Assert.Contains(e.Issues, x => x.Code == "DOMAIN" && x.Path.StartsWith("$.roster[", StringComparison.Ordinal));
        var copy = new FieldEditor(JsonData.Read<FieldScenario>(JsonData.Write(e.Draft)));
        int i = rover.Position.X + original.Map.Width * rover.Position.Z;
        Assert.False(copy.CanPlay);
        Assert.False(copy.Draft.Map.Land[i]);
        Assert.Equal(-3, copy.Draft.Map.Heights[i]);
        Assert.Equal(original.Generation, copy.Draft.Generation);
        Assert.Equal(rover, copy.Draft.Roster.Single(u => u.Id == rover.Id));
        Assert.Equal(source, JsonData.Write(original));
        e.Undo();
        Assert.True(e.CanPlay);
        Assert.Same(original, e.Draft);
    }

    [Fact]
    public void DragClipsCircularEdgesTouchesEachCellOnceAndIsOneCommand()
    {
        var e = Empty();
        var original = e.Draft;
        e.Paint("raise", [(0, 0), (1, 0), (0, 0), (1, 0)], 3, 1);
        Assert.Equal(1, e.Revision);
        var after = e.Draft;
        int[] changed = [0, 1, 2, 15, 16];
        for (int i = 0; i < after.Map.Heights.Length; i++)
            Assert.Equal(changed.Contains(i) ? 4 : 1, after.Map.Heights[i]);
        e.Undo();
        Assert.Same(original, e.Draft);
        Assert.False(e.CanUndo);
        Assert.True(e.CanRedo);
        e.Redo();
        Assert.Same(after, e.Draft);
        Assert.False(e.CanRedo);
        Assert.Equal(3, e.Revision);
        e.Paint("lower", [(14, 11)], 5, int.MaxValue);
        Assert.All(e.Draft.Map.Heights, x => Assert.True(x < 0));
        Assert.DoesNotContain(true, e.Draft.Map.Land);
    }

    [Fact]
    public void WaterLevelClassifiesButNeverMovesTheSeabedUnitsSlotsOrTasks()
    {
        var e = Ready();
        var slot = new FieldSlot("pad", "A", "ground", e.Draft.Roster[0].Position);
        e.PutSlot(slot);
        var before = e.Draft;
        e.WaterLevel(1);
        Assert.False(e.CanPlay);
        Assert.Equal(before.Map.Heights, e.Draft.Map.Heights);
        Assert.DoesNotContain(true, e.Draft.Map.Land);
        Assert.Equal(before.Regions, e.Draft.Regions);
        Assert.Equal(before.Roster, e.Draft.Roster);
        Assert.Equal(before.Slots, e.Draft.Slots);
        Assert.Equal(before.Tasks, e.Draft.Tasks);
        Assert.Contains(e.Issues, x => x.Path == "$.slots[0]");
        Assert.Contains(e.Issues, x => x.Path == "$.tasks[0]");
        e.Paint("land", [(1, 2)], 4);
        Assert.Equal(5, e.Draft.Map.Heights[31]);
        Assert.True(e.Draft.Map.Land[31]);
        e.Paint("water", [(1, 2)], 0);
        Assert.False(e.Draft.Map.Land[31]);
        e.Paint("height", [(1, 2)], -64);
        Assert.Equal(-64, e.Draft.Map.Heights[31]);
        e.Paint("height", [(1, 2)], 64);
        Assert.True(e.Draft.Map.Land[31]);
        Assert.False(e.CanPlay);
    }

    [Fact]
    public void IndependentMasksDisableStartUntilARealRepair()
    {
        var e = Ready();
        var rover = e.Draft.Roster[0];
        e.PutUnit(new("observer", "A", "tilt", new(3, 5, 4), true, 0));
        var before = e.Draft;
        e.Paint("airOff", [(3, 4)]);
        e.Paint("groundOff", [(1, 2)]);
        Assert.False(e.CanPlay);
        Assert.True(e.Draft.Regions.Air[31]);
        Assert.True(e.Draft.Regions.Ground[63]);
        Assert.Same(before.Map, e.Draft.Map);
        e.Paint("airOn", [(3, 4)]);
        Assert.Equal("$.roster[0]", Assert.Single(e.Issues).Path);
        e.Paint("groundOn", [(1, 2)]);
        Assert.True(e.CanPlay);
        e.Paint("height", [(1, 2)], 5);
        Assert.Equal(rover, e.Draft.Roster[0]);
        Assert.False(e.CanPlay);
        e.PutUnit(rover with { Position = new(1, 5, 2) });
        Assert.True(e.CanPlay);
        e.Undo();
        Assert.False(e.CanPlay);
        e.Redo();
        Assert.True(e.CanPlay);
    }

    [Fact]
    public void PutReplacesAllFieldsByOrdinalIdAndDeleteNeverCascades()
    {
        var e = Ready();
        var third = new FieldTeam("a", "三組", "#EE4499", "manual", "keep");
        e.PutTeam(third);
        Assert.False(e.CanPlay);
        Assert.Equal(3, e.Draft.Teams.Length);
        e.PutTeam(third with { Name = "桃組" });
        var alternate = new FieldUnit("one", "a", "tilt", new(3, 12, 8), false, 24, 10);
        e.PutUnit(alternate);
        Assert.Equal(2, e.Draft.Roster.Length);
        Assert.Equal(alternate, e.Draft.Roster[0]);
        Assert.Equal("桃組", e.Draft.Teams[2].Name);
        e.DuplicateUnit("one", "One", alternate.Position);
        Assert.Contains(e.Issues, x => x.Code == "OVERLAP");
        var duplicate = alternate with { Id = "One" };
        Assert.Equal(duplicate, e.Draft.Roster[^1]);
        e.PutUnit(duplicate with { Team = "A", Position = new(1, 8, 9) });
        var task = new FieldTask("ridge", "bonus", "air", 4, 4, 6);
        e.PutTask(task);
        Assert.Equal(task, Assert.Single(e.Draft.Tasks));
        e.PutSlot(new("spare", "A", "ground", new(0, 1, 0)));
        var replacement = new FieldSlot("spare", "a", "air", new(2, 10, 3));
        e.PutSlot(replacement);
        Assert.Equal(replacement, Assert.Single(e.Draft.Slots));
        Assert.True(e.CanPlay);
        var before = e.Draft;
        e.Delete("team", "a");
        Assert.False(e.CanPlay);
        Assert.Equal(before.Roster, e.Draft.Roster);
        Assert.Equal(before.Slots, e.Draft.Slots);
        e.Delete("unit", "one");
        e.Delete("slot", "spare");
        Assert.True(e.CanPlay);
        e.Delete("task", "ridge");
        Assert.False(e.CanPlay);
        for (int i = 0; i < 4; i++) e.Undo();
        Assert.Same(before, e.Draft);
    }

    [Fact]
    public void InvalidChangesAndNoOpsPreserveBothHistoryDirections()
    {
        var e = Ready();
        e.Paint("height", [(5, 7)], 64);
        var before = e.Draft;
        e.Paint("lower", [(3, 3)]);
        var after = e.Draft;
        e.Undo();
        long revision = e.Revision;
        Assert.Throws<ValidationError>(() => e.Apply("bad", before with { TimeLimitSeconds = 0 }));
        Assert.Throws<ValidationError>(() => e.WaterLevel(32));
        Assert.Throws<ValidationError>(() => e.Paint("raise", [(3, 3), (5, 7)]));
        Assert.Throws<ValidationError>(() => e.Paint("lower", [(0, 1)], int.MaxValue));
        Assert.Throws<ValidationError>(() => e.Paint("land", [(0, 0)], 0));
        Assert.Throws<ValidationError>(() => e.Paint("water", [(0, 0)], -1));
        Assert.Throws<ValidationError>(() => e.Paint("groundOn", [(1, 1), (15, 11)]));
        Assert.Throws<ValidationError>(() => e.Paint("airOff", [(2, 3)], radius: -1));
        Assert.Throws<ValidationError>(() => e.Paint("unknown", []));
        Assert.Throws<ValidationError>(() => e.Delete("team", "C"));
        Assert.Throws<ValidationError>(() => e.Delete("unknown", "A"));
        Assert.Throws<ValidationError>(() => e.DuplicateUnit("missing", "new", new(0, 1, 2)));
        Assert.Throws<ValidationError>(() => e.DuplicateUnit("one", "two", new(0, 1, 2)));
        Assert.Throws<ValidationError>(() => e.PutTeam(before.Teams[0] with { Color = "red" }));
        e.Paint("height", [(5, 7)], 64);
        e.Paint("lower", []);
        e.Paint("airOn", [(0, 0)]);
        e.PutUnit(before.Roster[0]);
        e.WaterLevel(before.Map.SeaLevel);
        e.Apply("unchanged", before with { });
        Assert.True(e.CanUndo);
        Assert.True(e.CanRedo);
        Assert.Equal(revision, e.Revision);
        Assert.Same(before, e.Draft);
        e.Redo();
        Assert.Same(after, e.Draft);
        e.Undo();
        e.Paint("lower", [(2, 0)]);
        Assert.False(e.CanRedo);
        Assert.Equal(revision + 3, e.Revision);
        e.Redo();
        Assert.Equal(revision + 3, e.Revision);
        Assert.Equal(1, e.Draft.Map.Heights[48]);
    }

    [Fact]
    public void BoundedHistoryDropsOnlyTheOldestChangesAndNeverReusesRevisions()
    {
        var e = Empty();
        for (int i = 1; i <= 150; i++) e.Apply("seed", e.Draft with { MatchSeed = i + 100 });
        Assert.Equal(150, e.Revision);
        for (int i = 0; i < 128; i++) e.Undo();
        Assert.Equal(122, e.Draft.MatchSeed);
        Assert.False(e.CanUndo);
        e.Undo();
        Assert.Equal(278, e.Revision);
        for (int i = 0; i < 128; i++) e.Redo();
        Assert.Equal(250, e.Draft.MatchSeed);
        Assert.Equal(406, e.Revision);
    }
}
