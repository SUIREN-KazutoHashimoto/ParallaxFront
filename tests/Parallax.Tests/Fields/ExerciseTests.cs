using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public sealed class ExerciseTests
{
    private static FieldLibrary Library(Sandbox box) => new(Sandbox.Input("content"), box.At("user"));

    [Fact]
    public void FixedMapAndEditedJsonRetainTheSameBuiltInOwners()
    {
        using var box = new Sandbox();
        var library = Library(box);
        var original = library.BuiltIn("exercise");
        var s = original.Draft;
        Assert.Equal(9, s.UnitCatalog.Length);
        Assert.Equal(18, s.Roster.Length);
        Assert.All(s.Teams, t =>
        {
            Assert.Equal(900, t.Budget);
            Assert.Equal(878, FieldGear.Spent(s, t.Id));
            Assert.Equal(9, s.Roster.Where(u => u.Team == t.Id).Select(u => u.Type).Distinct().Count());
        });
        var path = box.At("exercise.json");
        var edited = s with { Roster = s.Roster.SetItem(0, s.Roster[0] with { Equipment = new("rig", []) }) };
        FieldLibrary.WriteNew(path, edited);
        var restored = library.LoadSnapshot(FieldLibrary.Read(path));
        Assert.Equal(JsonData.Text(original.Lock), JsonData.Text(restored.Lock));
        Assert.Equal(JsonData.Text(edited), JsonData.Text(restored.Draft));
        Assert.Equal(858, FieldGear.Spent(restored.Draft, "A"));
        Assert.Empty(new FieldSession(restored).Observe(new(Perspective.Unit, "A1")).Units.Single().Known);
    }

    [Fact]
    public void AllModelsMoveAndTheDefaultJetsAlwaysHaveReceivedDestinations()
    {
        using var box = new Sandbox();
        var session = new FieldSession(Library(box).BuiltIn("exercise"));
        var moved = new HashSet<string>();
        session.Committed += frame =>
        {
            foreach (var u in frame.State.Units.Where(u => u.Mode == "move"))
                moved.Add(u.Type);
        };
        session.Finish();
        Assert.Equal(9, moved.Count);
        Assert.Equal(new SurveyResult(560, "score", "B"), session.Result);
        Assert.Equal([42, 44], session.State.Teams.Select(t => t.Score));
        Assert.DoesNotContain(session.Events, e => (e.UnitId is "A4" or "B4") && e.After == "hold");
        Assert.All(session.Events.Where(e => e.Reason == "toward-known"), e =>
            Assert.Contains(session.Events, receipt => receipt.Reason == "received" && receipt.UnitId == e.UnitId &&
                receipt.NoticeId == e.NoticeId && receipt.Sequence < e.Sequence));
    }

    [Fact]
    public void NewUnitDefinitionAndChargeAreOneUndoableEdit()
    {
        using var box = new Sandbox();
        var library = Library(box);
        var s = FieldGenerator.Empty(12, 12);
        var team = s.Teams[0];
        var kind = library.BuiltIn("exercise").Draft.UnitCatalog.Single(t => t.ShapeId == "infantry");
        var unit = new FieldUnit("Scout", team.Id, kind.Id, new(1, 1, 1), false, 0);
        var editor = new FieldEditor(s with { Teams = s.Teams.SetItem(0, team with { Budget = 20 }) });
        Assert.Equal("BUDGET", Assert.Throws<ValidationError>(() => editor.PutUnit(unit, kind)).Code);
        Assert.False(editor.CanUndo);
        Assert.Equal(4, editor.Draft.UnitCatalog.Length);
        editor.PutUnit(unit with { Equipment = new("rig", []) }, kind);
        Assert.Equal(20, FieldGear.Spent(editor.Draft, team.Id));
        Assert.Equal(5, editor.Draft.UnitCatalog.Length);
        editor.Undo();
        Assert.Empty(editor.Draft.Roster);
        Assert.Equal(4, editor.Draft.UnitCatalog.Length);
        editor.Redo();
        Assert.Equal(20, FieldGear.Spent(editor.Draft, team.Id));
        Assert.Equal(5, editor.Draft.UnitCatalog.Length);
    }

    [Fact]
    public void MalformedInputTreeCannotBeTraversedBySwap()
    {
        var broken = new GearNode("rig", [new("other", [])]);
        Assert.Throws<ArgumentException>(() => FieldGear.Swap(broken, "link", "radio"));
        Assert.False(FieldGear.Valid(broken));
    }
}
