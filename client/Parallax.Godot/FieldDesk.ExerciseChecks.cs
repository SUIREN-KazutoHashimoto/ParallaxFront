#if DEBUG
using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Client;

internal partial class FieldDesk
{
    internal async void CheckExercise(string output)
    {
        var checks = new List<string>();
        void Check(bool pass, string what)
        {
            if (!pass) throw new InvalidOperationException(what);
            checks.Add(what);
        }
        static void Press(Button b)
        {
            if (!b.IsVisibleInTree() || b.Disabled) throw new InvalidOperationException("Unavailable control " + b.Text);
            b.EmitSignal(BaseButton.SignalName.Pressed);
        }
        static void Choose(OptionButton option, int at)
        {
            if (!option.IsVisibleInTree() || option.Disabled) throw new InvalidOperationException("Disabled option");
            option.Select(at);
            option.EmitSignal(OptionButton.SignalName.ItemSelected, at);
        }
        async Task Shot(string name)
        {
            for (int i = 0; i < 2; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            Check(image != null && !image.IsEmpty() && image.SavePng(Path.Combine(output, name + ".png")) == Error.Ok, name);
            GD.Print("Exercise " + name);
        }

        try
        {
            if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("A desktop is required.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetWindow().Size = new(1280, 800);
            GetWindow().Position = new(38, 82);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Press(presets[3]);
            Check(Draft.ScenarioId == "exercise" && board.VisibleIds.Length == 18 &&
                focusUnits.Count == 5 && view.Equipment.Length == 18, "Nine unit types on both sides");
            await Shot("exercise");
            Press(overview);
            await Shot("overview");
            string[] shapes = ["infantry", "tank", "carrier", "jet", "ship"];
            for (int i = 0; i < 5; i++)
            {
                Press(focusUnits[i]);
                Check(selected == $"A{i + 1}" && board.HasShape(selected, shapes[i]), "Choose " + shapes[i]);
                Expand(true, true);
                await Shot(shapes[i]);
                Expand(false);
            }
            Press(focusUnits[0]);
            Press(pages[1]);
            await Shot("deployment");
            var before = Draft;
            Press(equipmentButton);
            await Shot("gear");
            Choose(sockets["link"], 2);
            Check(sockets["link/channel"].Selected == 1 && gearTotal.Text == "36 点", "Exchange parent with child intact");
            Choose(sockets["link"], 0);
            Choose(sockets["trim"], 1);
            Check(sockets["link/channel"].Disabled && sockets["trim/badge"].Disabled &&
                gearTotal.Text == "25 点", "Removing parents drops descendant cost");
            CloseDialog();
            Check(before == Draft, "Cancel refit leaves draft unchanged");
            Press(equipmentButton);
            gearBudget.Text = "877";
            gearBudget.EmitSignal(LineEdit.SignalName.TextChanged, gearBudget.Text);
            Check(gearApply.Disabled && gearBalance.Text.Contains("1 点超過"), "Reject a one-point shortfall");
            await Shot("over-limit");
            gearBudget.Text = "878";
            gearBudget.EmitSignal(LineEdit.SignalName.TextChanged, gearBudget.Text);
            Check(!gearApply.Disabled, "Allow exact cost");
            Choose(sockets["link"], 0);
            Choose(sockets["trim/badge"], 2);
            Press(gearApply);
            Check(Draft.Teams[0].Budget == 878 && FieldGear.Spent(Draft, "A") == 867 &&
                !view.Units.Single(u => u.Id == "A1").Known.Any() && board.HasShape("A1", "infantry", "wave"),
                "Detached receiver changes preview, visible crest and total");
            Press(equipmentButton);
            Press(gearReset);
            Choose(sockets["map"], 0);
            Press(gearApply);
            Press(start);
            Press(toggle);
            Press(step);
            Press(audienceButtons[2]);
            Check(view.Equipment.Length == 1 && board.VisibleIds.SequenceEqual(["A1"]) &&
                view.Units.Single().Reason == "no-chart" && view.Units.Single().Known.Length > 0 &&
                linkStatus.Text.Contains("地図なし"), "Personal view receives messages and waits without map");
            toast.Visible = false;
            await Shot("personal");
            Press(audienceButtons[1]);
            Check(view.Equipment.Length == 9 && board.VisibleIds.All(id => id.StartsWith('A')), "Only own team is presented");
            Press(audienceButtons[0]);
            game.Finish();
            Arrived();
            Check(saved != null && File.Exists(Path.Combine(saved, "match.json")), "Refitted match saved");
            CloseDialog();
            SwitchTo(FieldRecording.Verify(saved!).Replay());
            Seek(1);
            Press(audienceButtons[2]);
            Check(view.Equipment.Length == 1 && view.Equipment.Single().At("map") == null &&
                view.Units.Single().Reason == "no-chart", "Rewind restores loadout and isolated action");
            Prepare(library.BuiltIn("integrated"), true);
            Press(enterEditor);
            Press(pages[1]);
            Check(kindSelect.ItemCount == 9 && Editing.UnitCatalog.Length == 4, "Legacy map can select new types without mutating catalog");
            Choose(entity, 1);
            Choose(kindSelect, 4);
            Press(equipmentButton);
            Choose(sockets["trim"], 2);
            Choose(sockets["trim/badge"], 2);
            Press(gearApply);
            Press(putEntity);
            Check(Editing.UnitCatalog.Length == 5 && Editing.Roster[0].Type == "infantry" &&
                board.HasShape(Editing.Roster[0].Id, "infantry", "wave"), "Editor adds new kind and equipped unit atomically");
            await Shot("editor");
            Press(undo);
            Check(Editing.UnitCatalog.Length == 4, "Undo restores the original four-type catalog");
            Press(redo);
            Check(Editing.UnitCatalog.Length == 5 && Editing.Roster[0].Equipment != null, "Redo restores modeled gear");
            Press(pages[3]);
            Choose(entity, 1);
            settings["budget"].Text = "1";
            Press(putEntity);
            Check(work!.Issues.Any(i => i.Code == "BUDGET") && export.Disabled && applyEditor.Disabled,
                "Editor blocks starting and exporting an over-budget draft");
            await Shot("team");
            Press(undo);
            Check(work.CanPlay, "Undo re-enables play");
            Prepare(library.BuiltIn("exercise"), true);
            Press(start);
            Press(toggle);
            Expand(true, true);
            board.DisplaySample(view, 0);
            float lowestBoot = 100, highestBoot = -100;
            var firstPose = shapes.Select((_, i) => board.Body($"A{i+1}")).ToArray();
            for (int tick = 1; tick <= 18; tick++)
            {
                game.SingleStep();
                board.DisplaySample(game.Observe(new(Perspective.All), 0), 0);
                var (low, high) = board.BootGaps("A1");
                lowestBoot = Mathf.Min(lowestBoot, low);
                highestBoot = Mathf.Max(highestBoot, high);
            }
            board.DisplaySample(game.Observe(new(Perspective.All), 0), .63f);
            Check(lowestBoot > -.003f && highestBoot > .10f, "Boot contact and swing clear the actual terrain");
            var frozen = shapes.Select((_, i) => board.Body($"A{i+1}")).ToArray();
            Check(frozen.Zip(firstPose).All(pair => pair.First.Origin.DistanceTo(pair.Second.Origin) > 2),
                "All five models advanced beyond their starting points");
            board.Present(game.Observe(new(Perspective.All)), "A1", 0);
            Check(frozen.Select((pose, i) => board.Body($"A{i+1}").IsEqualApprox(pose)).All(x => x),
                "Pause keeps all five fractional poses");
            Check(board.ActiveDust("A2") && board.ActiveDust("A3") && board.HasWake("A5"),
                "Moving vehicles and ship carry surface effects");
            foreach (string shape in shapes)
            {
                string id = Draft.Roster.First(u => u.Type == shape).Id;
                board.ViewActor(id);
                await Shot("moving-" + shape);
            }
            float roll = 0, biggestTurn = 0;
            var prior = board.Body("A4").Basis.X;
            while (game.Tick < 168)
            {
                game.SingleStep();
                board.DisplaySample(game.Observe(new(Perspective.All), 0), .25f);
                var attitude = board.Body("A4").Basis;
                biggestTurn = Mathf.Max(biggestTurn, prior.AngleTo(attitude.X));
                roll = Mathf.Max(roll, Mathf.Abs(attitude.Z.Y));
                prior = attitude.X;
                if (game.Tick == 161)
                {
                    board.ViewActor("A4");
                    await Shot("jet-bank");
                }
            }
            Check(roll > .4f && biggestTurn < .42f && prior.Z > .99f, "Bank, turn and roll out across observed intervals");
            board.Present(game.Observe(new(Perspective.Unit, "A1")), "A1", 0);
            Check(board.RenderedCount == 1 && !board.ActiveDust("A2") && !board.HasWake("A5"),
                "Perspective change discards other bodies and surface effects");
            Expand(false);
            game.Finish();
            Arrived();
            Check(!game.Events.Any(e => (e.UnitId is "A4" or "B4") && e.After == "hold"), "Both jets have continuous tasks in the fixed exercise");
            Check(saved != null && FieldRecording.Verify(saved).Result == game.Result, "Motion sample recording verifies independently");
            OutputFiles.WriteNew(Path.Combine(output, "exercise.json"), JsonData.Write(new { checks, game.Result }));
            GD.Print($"Exercise passed {checks.Count} assertions and captures");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr($"Exercise UI check failed: {e}");
            GetTree().Quit(1);
        }
    }
}

internal partial class FieldBoard
{
    internal int RenderedCount => actors.Count;
    internal bool ActiveDust(string id) => actors.TryGetValue(id, out var a) &&
        a.Effect!.GetShaderParameter("activity").AsSingle() >= .9f;

    internal (float Low, float High) BootGaps(string id)
    {
        var model = actors[id].Model;
        float low = 100, high = -100;
        foreach (string name in new[] { "LeftBoot", "RightBoot" })
        {
            var foot = model.Transform * model.GetNode<Node3D>(name).Transform;
            float gap = 100;
            foreach (float x in new[] { -.072f, 0, .185f })
            {
                var sole = foot * new Vector3(x, -.104f, 0);
                gap = Mathf.Min(gap, sole.Y - terrain.Height(sole.X, sole.Z));
            }
            low = Mathf.Min(low, gap);
            high = Mathf.Max(high, gap);
        }
        return (low, high);
    }

    internal bool HasShape(string id, string shape, string? badge = null) =>
        actors.TryGetValue(id, out var a) && a.Model.Visible && a.Shape == shape && (badge == null || a.Badge == badge);
    internal void ViewActor(string id)
    {
        selected = id;
        Visit(false);
    }
}
#endif
