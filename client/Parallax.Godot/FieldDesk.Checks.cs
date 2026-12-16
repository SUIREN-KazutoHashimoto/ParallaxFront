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
    internal async void Check(string output)
    {
        var checks = new List<string>();
        void Require(bool ok, string what)
        {
            if (!ok) throw new InvalidOperationException(what);
            checks.Add(what);
        }
        void Press(Button b)
        {
            if (!b.IsVisibleInTree() || b.Disabled) throw new InvalidOperationException("Unavailable control " + b.Text);
            b.EmitSignal(BaseButton.SignalName.Pressed);
        }
        async Task Shot(string name)
        {
            for (int i = 0; i < 2; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            Require(image != null && !image.IsEmpty() && image.SavePng(Path.Combine(output, name + ".png")) == Error.Ok, name);
            OutputFiles.WriteNew(Path.Combine(output, name + ".json"), JsonData.Write(view));
            GD.Print("Fields " + name);
        }
        try
        {
            if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("A desktop is required.");
            GetWindow().Size = new(1280, 800);
            GetWindow().Position = new(38, 82);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await Shot("integrated");
            Require(board.VisibleIds.Length == 8 && game.Status == Progress.Ready, "Ready on four layers");
            foreach (var layer in new[] { "ground", "air", "surface", "underwater" })
            {
                var u = view.Units.First(row => row.Layer == layer);
                var p = u.Position;
                Require(board.ProjectCell(board.Project(p.X, p.Z)) == (p.X, p.Z), layer + " projection");
                Select(u.Id);
                Press(follow);
                Expand(true, true);
                Require(board.Following && board.Underwater == (layer == "underwater"), layer + " close view");
                await Shot(layer);
                Expand(false);
                Press(overview);
            }
            Press(presets[1]);
            Require(!view.Units.Any(u => u.Layer == "ground") && view.Units.Any(u => u.Layer == "air"), "Sea with air");
            await Shot("sea-preset");
            Press(presets[0]);
            Require(view.Units.All(u => u.Layer is "ground" or "air"), "Ground with air");
            await Shot("ground-preset");
            Press(presets[2]);
            Press(pages[1]);
            var first = Draft.Roster[0];
            var water = Draft.Slots.First(t => t.Layer == "surface").Position;
            Place(water.X, water.Z);
            Require(first == Draft.Roster[0], "Reject land placement on water");
            toast.Visible = false;
            Press(fixedUnit);
            Require(Draft.Roster[0].Fixed, "Lock selected unit");
            await Shot("placement");
            Press(fixedUnit);
            Press(pages[2]);
            await Shot("settings");
            Press(start);
            var id = game.Id;
            Require(game.Status == Progress.Running, "Start from selected preset");
            game.Advance(TimeSpan.FromSeconds(1.8));
            Arrived();
            Press(toggle);
            Press(step);
            Require(game.Tick == 19, "Step from pause");
            Select("B1");
            Press(audienceButtons[2]);
            Require(board.VisibleIds.SequenceEqual(["B1"]) && view.History.All(e => e.UnitId == null || e.UnitId == "B1"), "Unit scope");
            string state19 = JsonData.Text(view);
            Press(follow);
            await Shot("observer");
            for (int i = 0; i < 32; i++) board.Rig.Move(Vector3.Up, .1, true, false);
            board.FreeCamera();
            Require(game.Tick == 19 && board.Rig.Height > 600, "Free ascent above a paused map");
            Press(overview);
            Press(audienceButtons[0]);
            Press(fast);
            Press(toggle);
            game.Advance(TimeSpan.FromSeconds(3));
            Arrived();
            Require(game.Tick == 139 && view.Units.Length == 8 && board.VisibleIds.Length == 8, "4x progress, all teams");
            await Shot("match");
            game.Finish();
            Arrived();
            Require(saved != null && File.Exists(Path.Combine(saved, "match.json")), "Complete verified recording");
            await Shot("result");
            CloseDialog();
            SwitchTo(FieldRecording.Verify(saved!).Replay());
            Select("B1");
            Press(audienceButtons[2]);
            timeline.Value = 19;
            Require(game.Id == id && game.IsReplay && JsonData.Text(view) == state19, "Replay reproduces private projection");
            await Shot("replay");
            CloseDialog();
            Prepare(content);
            Press(start);
            Require(game.Id != id, "Retry creates new identity");
            game.Finish();
            Arrived();
            Require(saved != null && game.IsReplay == false, "Repeat verified recording");
            CloseDialog();
            OutputFiles.WriteNew(Path.Combine(output, "fields.json"), JsonData.Write(new
            {
                build = Product.Build, passed = true, checks, game.Result, game.State.Teams
            }));
            GD.Print($"Field UI checks passed: {checks.Count}");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr($"Field UI check failed: {e}");
            GetTree().Quit(1);
        }
    }
}
#endif
