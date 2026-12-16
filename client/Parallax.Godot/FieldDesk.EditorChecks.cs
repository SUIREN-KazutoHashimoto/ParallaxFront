#if DEBUG
using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private async Task CheckEditor(Action<Button> press, Action<bool, string> require, Func<string, Task> shot)
    {
        void Cell(int x, int z)
        {
            inputX.Text = x.ToString();
            inputZ.Text = z.ToString();
            EnterCell();
        }
        void Choose(OptionButton option, int at)
        {
            option.Select(at);
            option.EmitSignal(OptionButton.SignalName.ItemSelected, at);
        }
        string before = JsonData.Text(content.Lock);
        press(enterEditor);
        press(createMap);
        fileName.Text = "16";
        fileId.Text = "12";
        press(commitFile);
        require(work!.Issues.Count == 3 && applyEditor.Disabled && export.Disabled && !saveAs.Disabled, "Unfinished maps can only be saved privately");
        await shot("empty");
        press(brushes["water"]);
        settings["height"].Text = "5";
        settings["radius"].Text = "1";
        TraceStroke(1, 8, true);
        TraceStroke(10, 8, false);
        CommitStroke();
        string channel = JsonData.Text(Editing.Map);
        require(Editing.Map.Heights[8 * 16 + 4] == -5, "Interpolate missing cells of a drag");
        press(undo);
        require(!work.CanUndo && Editing.Map.Land.All(v => v), "One stroke one command");
        press(redo);
        require(channel == JsonData.Text(Editing.Map), "Redo terrain");
        press(brushes["airOff"]);
        settings["radius"].Text = "0";
        Cell(6, 7);
        require(!Editing.Regions.Air[118] && Editing.Regions.Ground[118], "Independent air mask");
        await shot("air-mask");
        press(saveAs);
        fileName.Text = "halfway";
        press(commitFile);
        require(new DraftStore(library).Read(Path.Combine(library.Drafts, "halfway.json")).Draft.Roster.IsEmpty,
            "Reopen incomplete grid");

        press(pages[1]);
        entityId.Text = "Blue";
        Cell(2, 2);
        press(putEntity);
        require(Editing.Roster.Length == 1, "Place first ground vehicle");
        Cell(3, 2);
        press(putEntity);
        press(undo);
        require(CurrentUnit()?.Position.X == 2 && editX == 2 && editZ == 2, "Undo resyncs destination to the selected unit");
        press(redo);
        require(CurrentUnit()?.Position.X == 3 && editX == 3, "Redo resyncs selection");
        press(undo);
        settings["delay"].Text = "3";
        press(putEntity);
        require(CurrentUnit() is { DelayTicks: 3, Position.X: 2 }, "Changing delay does not silently redo movement");
        press(undo);
        press(toggleSlot);
        Cell(2, 2);
        press(putEntity);
        Cell(3, 2);
        press(putEntity);
        press(undo);
        require(editX == 2 && editZ == 2 && Editing.Slots.Single().Position.X == 2, "Restore selected slot position");
        press(removeEntity);
        press(toggleSlot);
        press(addEntity);
        entityId.Text = "Red";
        Choose(teamSelect, 1);
        Choose(kindSelect, 3);
        Cell(11, 2);
        press(putEntity);
        require(Editing.Roster.Length == 2 && Editing.Roster[1].Team == "B" &&
            Editing.Roster[1].Position.Y > 1, "Place aircraft independently");
        Cell(12, 3);
        press(duplicate);
        require(Editing.Roster.Length == 3, "Duplicate unit");
        press(removeEntity);
        require(Editing.Roster.Length == 2, "Delete duplicate");
        CycleEntity(-1);
        require(CurrentUnit()?.Id == "Red" && editX == 11 && editZ == 2, "Back from new selects last piece");
        press(pages[0]);
        Cell(7, 5);
        press(pages[1]);
        require(CurrentUnit() == null && editX == 7 && editZ == 5, "Map destination does not move a previous selection");
        await shot("roster");
        press(pages[2]);
        Cell(4, 2);
        press(putEntity);
        Cell(6, 2);
        press(putEntity);
        _UnhandledKeyInput(new InputEventKey { Pressed = true, CtrlPressed = true, Keycode = Key.Z });
        require(editX == 4 && editZ == 2 && Editing.Tasks.Single().X == 4, "Keyboard undo restores task destination");
        require(!applyEditor.Disabled && !export.Disabled, "Complete manually authored scenario");
        press(pages[3]);
        Choose(entity, 1);
        teamDisplay.Text = "青葉";
        accent.Text = "#00A88C";
        press(putEntity);
        require(Editing.Teams[0].Name == "青葉" && Editing.Teams[0].Color == "#00A88C", "Custom team name and color");
        press(pages[4]);
        settings["duration"].Text = "12";
        settings["limit"].Text = "1";
        settings["hour"].Text = "13";
        timing.Text = "6, 12";
        press(updateRules);
        require(Editing.PhaseTimesSeconds.SequenceEqual([6, 12]) && Editing.Environment.Hour == 13, "Environment and schedule set");
        await shot("rules");
        press(pages[0]);
        press(brushes["water"]);
        settings["radius"].Text = "0";
        Cell(2, 2);
        require(applyEditor.Disabled && work.Issues.Any(p => p.Code == "DOMAIN"), "Invalid placement survives terrain edit");
        press(issues);
        await shot("invalid");
        CloseDialog();
        press(undo);
        require(!applyEditor.Disabled && work.CanRedo, "Undo releases start gate");
        press(saveAs);
        fileName.Text = "coast";
        press(commitFile);
        var opened = new DraftStore(new FieldLibrary(library.DataRoot, library.UserRoot)).Read(Path.Combine(library.Drafts, "coast.json"));
        require(JsonData.Text(opened.Draft.Map) == channel && opened.Draft.ScenarioId != Editing.ScenarioId, "Reopen with new identity and preserved channel");
        EnterEditor(opened, name: "coast");
        press(export);
        fileId.Text = "demo.channel";
        fileName.Text = "水路の調査";
        await shot("export");
        press(commitFile);
        require(source.Lock.Scenario.StartsWith("demo.channel:", StringComparison.Ordinal) && source.NameOf(Editing.UnitCatalog[0]) == "調査車",
            "Locale and profile after export");
        require(before == JsonData.Text(library.BuiltIn("integrated").Lock), "Content source unchanged");
        press(applyEditor);
        press(start);
        require(game.Status == Progress.Running && placement == null && chat == null, "Manual editor plays without local inference");
        game.Finish();
        Arrived();
        require(game.Result == new SurveyResult(11, "score", "A") && saved != null &&
            FieldRecording.Verify(saved).Result == game.Result, "Manual creation end to end");
        await shot("manual-result");
        CloseDialog();
    }
}
#endif
