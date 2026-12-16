using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Tests.Fields;

public sealed class DraftStoreTests
{
    [Fact]
    public void PrivateCopyHasFreshIdentityAndStrictProvenance()
    {
        using var box = new Sandbox();
        Sandbox.Copy(Sandbox.Input("content"), box.At("data"));
        var library = new FieldLibrary(box.At("data"), box.At("private"));
        var before = library.BuiltIn("integrated");
        var store = new DraftStore(library);
        var editor = new FieldEditor(FieldGenerator.Empty(12, 13));
        editor.Paint("water", [(3, 6)], 8, 1);
        var file = store.SaveAs("水辺の下書き", before, editor.Draft);
        var reopened = new DraftStore(new FieldLibrary(box.At("data"), box.At("private"))).Read(file);
        Assert.Equal(file, Assert.Single(store.Names()));
        Assert.NotEqual(before.Draft.ScenarioId, reopened.Draft.ScenarioId);
        Assert.NotEqual(editor.Draft.ScenarioId, reopened.Draft.ScenarioId);
        Assert.Equal(JsonData.Text(editor.Draft.Map), JsonData.Text(reopened.Draft.Map));
        Assert.Equal(JsonData.Text(editor.Draft.Generation), JsonData.Text(reopened.Draft.Generation));
        Assert.False(new FieldEditor(reopened.Draft).CanPlay);
        Assert.Throws<ValidationError>(() => new FieldSession(reopened));
        Assert.Throws<IOException>(() => store.SaveAs("水辺の下書き", before, before.Draft));
        Assert.Throws<ValidationError>(() => store.SaveAs("../data", before, before.Draft));
        Assert.Equal(JsonData.Text(before.Lock), JsonData.Text(library.BuiltIn("integrated").Lock));
        File.AppendAllText(box.At("data/mods/pf.survey/units/rover.json"), "\n");
        Assert.Equal("CONTENT_CHANGED", Assert.Throws<ValidationError>(() => store.Read(file)).Code);
    }

    [Fact]
    public void EntirelyManualGameSurvivesAnotherSessionAndOneTickRestoration()
    {
        using var box = new Sandbox();
        var library = new FieldLibrary(Sandbox.Input("content"), box.At("works"));
        var editor = new FieldEditor(FieldGenerator.Empty(16, 12));
        editor.PutUnit(new("Blue", "A", "rover", new(1, 1, 2), true, 0));
        editor.PutUnit(new("Amber", "B", "tilt", new(11, 4, 2), true, 0));
        editor.PutTask(new("square", "collect", "any", 2, 2, 0));
        editor.Apply("1 点", editor.Draft with
        {
            Environment = new(19, "rain"), ScoreRule = new(1, 2, 1, "share"),
            TimeLimitSeconds = 24, PhaseTimesSeconds = [12, 24]
        });
        Assert.True(editor.CanPlay);
        var name = new DraftStore(library).SaveAs("夕暮れ", library.BuiltIn("sea"), editor.Draft);
        var copy = new DraftStore(new FieldLibrary(library.DataRoot, library.UserRoot)).Read(name);
        Assert.Equal(JsonData.Text(editor.Draft with { ScenarioId = copy.Draft.ScenarioId }), JsonData.Text(copy.Draft));
        var manual = new FieldSession(copy);
        var recording = new FieldRecording(box.At("known"), manual);
        manual.Finish();
        recording.Commit();
        Assert.Equal(new SurveyResult(1, "score", "A"), manual.Result);
        Assert.Equal(manual.Result, FieldRecording.Verify(recording.Target).Result);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(5, 61)]
    public void InvalidScheduleStaysEditableButCannotStart(int first, int second)
    {
        var source = FieldGenerator.Generate(FieldGenerator.Default("integrated"));
        var editor = new FieldEditor(source with { PhaseTimesSeconds = [first, second] });
        Assert.Contains(editor.Issues, e => e.Code == "PHASE_TIME");
        Assert.False(editor.CanPlay);
        editor.Apply("schedule", editor.Draft with { PhaseTimesSeconds = [1, 60] });
        Assert.True(editor.CanPlay);
    }
}
