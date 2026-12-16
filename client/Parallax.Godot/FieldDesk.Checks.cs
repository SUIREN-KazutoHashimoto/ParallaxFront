#if DEBUG
using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.App.Planning;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private sealed class TestModel : IPlacementModel
    {
        public int Calls { get; private set; }
        public bool Reject { get; set; } = true;
        public Task<ModelReply<PlacementReply>> PlaceAsync(RequestKey key, PlacementInput input, CancellationToken token)
        {
            Calls++;
            var taken = new HashSet<string>();
            PlacementReply response = Reject && key.TeamId == "B" ? new([new("X", "S")]) :
                new([.. input.Units.Select(u => new Assignment(u.UnitId, u.AllowedSlots.Reverse().First(taken.Add)))]);
            return Task.FromResult(new ModelReply<PlacementReply>(key, response));
        }
    }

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
            OutputFiles.WriteNew(Path.Combine(output, name + ".json"), EditingMap ? JsonData.Write(Editing) :
                question == null ? JsonData.Write(board.Displayed ?? view) : JsonData.Write(question.View));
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
            await CheckCamera(Require, Shot);
            await CheckTour(Require, Shot);
            await CheckLargeField(Press, Require, Shot);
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
            await Shot("field-match");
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
            Prepare(content);
            Press(pages[1]);
            Press(fixedUnit);
            Press(pages[2]);
            Press(placementSettings);
            Press(controllers[0]);
            Press(controllers[1]);
            modelName.Text = "example:local";
            await Shot("local-settings");
            Press(acceptSettings);
            var before = JsonData.Text(Draft);
            var fixedPiece = Draft.Roster[0];
            var simulation = new TestModel();
            simulatedModel = simulation;
            Press(start);
            ReadPlacement();
            Require(simulation.Calls == 2 && dialog != null && game.Status == Progress.Ready &&
                JsonData.Text(Draft) == before, "Invalid second team never starts or mutates the first");
            await Shot("placement-error");
            Press(manualPlacement);
            Require(Draft.Teams.All(t => t.Placement == "manual") && Draft.Roster[0] == fixedPiece && page == 1, "Return to manual with edits");
            Press(pages[2]);
            Press(placementSettings);
            Press(controllers[0]);
            Press(controllers[1]);
            Press(acceptSettings);
            simulation.Reject = false;
            Press(start);
            ReadPlacement();
            Require(simulation.Calls == 4 && game.Status == Progress.Running && Draft.Roster[0] == fixedPiece,
                "Valid placement commits both teams with fixed piece preserved");
            game.Finish();
            Arrived();
            CloseDialog();
            Require(simulation.Calls == 4 && saved != null && FieldRecording.Verify(saved).Result == game.Result,
                "Automatic completion and replay with no further inference");
            simulatedModel = null;
            Prepare(library.BuiltIn("integrated"));
            await CheckEditor(Press, Require, Shot);
            await CheckPhases(Press, Require, Shot);
            await CheckBranches(Press, Require, Shot);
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
