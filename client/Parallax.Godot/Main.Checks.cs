#if DEBUG
using Godot;
using Parallax.Adapters;
using Parallax.App;
using Parallax.Core;

namespace Parallax.Client;

public partial class Main
{
    // Opt-in integration check. Uses real Godot controls, frames and drawing, with a controlled clock.
    // The oracle runs in a separate process after this instance has shut down.
    private async void CheckUi(string evidence)
    {
        var checks = new List<string>();
        void Require(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
            checks.Add(label);
        }
        void Press(Button button)
        {
            if (button.Disabled || !button.IsVisibleInTree()) throw new InvalidOperationException("Unavailable control " + button.Text);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        void Elapse(double seconds)
        {
            Active.Advance(TimeSpan.FromSeconds(seconds));
            Committed();
        }
        async Task Capture(string name)
        {
            for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var image = GetViewport().GetTexture().GetImage();
            Require(image != null && !image.IsEmpty() && image.SavePng(Path.Combine(evidence, name + ".png")) == Error.Ok, name);
            OutputFiles.WriteNew(Path.Combine(evidence, name + ".json"), JsonData.Write(frame));
        }
        void B1()
        {
            Press(views[2]);
            Press(units[1]);
            Require(board.VisibleIds.SequenceEqual(["B1"]) && board.MarkerX == 60 && markerX.Text == "X 60    Z 20",
                "B1 sees only the delivered marker");
            Require(!JsonData.Text(frame).Contains("80", StringComparison.Ordinal) &&
                    !frame.History.Any(e => e.UnitId == "A1" || e.Reason == "marker" || e.Tick > 70), "No hidden history");
        }
        try
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("Use a graphical display for --check-ui.");
            GetWindow().Size = new(1280, 800);
            GetWindow().Position = new(38, 82);
            var tooltipFont = root.GetThemeFont("font", "TooltipLabel");
            Require(tooltipFont == GD.Load<Font>("res://fonts/NotoSansJP-Subset-Regular.otf") &&
                "標準 → 高精細 → 軽量".All(c => tooltipFont.HasChar(c)), "Tooltip font covers Japanese and arrows");
            Require(editing && setupPanel.Visible && board.VisibleIds.Length == 2, "Standard configuration");
            await Capture("setup");
            Expand(true, true);
            await Capture("roadside");
            for (int i = 0; i < 10; i++) board.Rig.Move(Vector3.Down, .1, false, false);
            board.FreeCamera();
            Require(board.Rig.Height is >= .44f and < .46f, "Low free camera stays above terrain");
            board.Rig.Look(new(0, -50));
            board.FreeCamera();
            await Capture("grass-level");
            for (int i = 0; i < 20; i++) board.Rig.Move(Vector3.Up, .1, true, false);
            board.Rig.Look(new(0, 270));
            board.FreeCamera();
            Require(board.Rig.Height > 200 && frame.Tick == 0, "Fast ascent with simulation still stopped");
            await Capture("high-altitude");
            var savedEye = board.Rig.Position;
            _UnhandledKeyInput(new InputEventKey { Keycode = Key.Key7, CtrlPressed = true, Pressed = true });
            toast.Visible = false;
            _UnhandledKeyInput(new InputEventKey { Keycode = Key.G, Pressed = true });
            board.Rig.Look(new(60, -80));
            for (int i = 0; i < 55; i++) board.Rig.Move(Vector3.Back, .1, false, false);
            Require(board.Rig.Mode == CameraMode.Surface && Mathf.Abs(board.Rig.Height - 1.65f) < .002f,
                "Follow the hillside independently of pitch");
            _UnhandledKeyInput(new InputEventKey { Keycode = Key.Key7, Pressed = true });
            Require(board.Rig.Position.DistanceTo(savedEye) < .001f && board.Rig.Mode == CameraMode.Free && frame.Tick == 0,
                "Restore saved aerial viewpoint");
            board.Roadside();
            board.Rig.Move(Vector3.Right, .1, false, true);
            board.FreeCamera();
            Require(board.Rig.Mode == CameraMode.Free && frame.Tick == 0, "Fine movement preserves preparation");
            board.Rig.Zoom(2);
            Require(board.Rig.ZoomLevel > 2, "Lens zoom at ground level");
            board.Overview();
            board.Rig.Look(new(11, 3));
            Require(board.Rig.Mode == CameraMode.Free, "Looking around leaves overview");
            board.Roadside();
            Expand(false);
            Place("A1", 41);
            Require(toast.Visible && PieceAt(0).X == 0, "Reject ground X=41");
            Place("B1", 41);
            Require(PieceAt(1).X == 41, "Accept air X=41");
            setup.Reset();
            UpdatePreview(false);
            Press(startButton);
            var first = Active.Id;
            Elapse(4);
            Press(pause);
            board.Follow();
            board.Zoom(1.05f);
            Elapse(3);
            Require(frame.Tick == 40 && board.Following, "Camera and pause preserve time");
            Expand(true);
            await Capture("air-follow");
            SelectUnit("A1");
            await Capture("ground-follow");
            SelectUnit("B1");
            Expand(false);
            Press(single);
            Require(frame.Tick == 41 && frame.Units[0].Mode == Motion.Boundary && frame.Units[1].Self.X == 41,
                "Boundary and single-step");
            board.Overview();
            Press(normal);
            Press(pause);
            Elapse(2.9);
            Press(pause);
            Require(frame.Tick == 70 && board.MarkerX == 80 && frame.Units[1].Known.X == 60, "All at tick 70");
            await Capture("boundary-t70-all");
            Press(views[1]);
            Require(frame.MarkerX == 60 && frame.Units.Length == 1, "Team B");
            B1();
            await Capture("boundary-t70-b1");
            Press(single);
            Require(frame.Tick == 71 && board.MarkerX == 80 && frame.Units.Single().Self.X == 61, "Receive at tick 71");
            await Capture("boundary-t71-b1");
            Press(views[0]);
            Press(fast);
            Press(pause);
            Elapse(.5);
            Require(results.Visible && Active.Result == new Outcome(90, "score", "B", new(0, 1)) && writer == null,
                "Standard result saved");
            OutputFiles.Trace(Path.Combine(evidence, "boundary.ndjson"), Active);
            await Capture("boundary-result");
            Press(playRecord);
            Require(Active.IsReplay && Active.Id == first, "Open recorded match with original ID");
            timeline.Value = 70;
            Require(frame.Tick == 70 && board.MarkerX == 80, "Seek to 70");
            B1();
            await Capture("replay-t70-b1");
            Press(recordsButton);
            Require(editing, "Exit replay");
            Press(startButton);
            Require(Active.Id != first, "New ID");
            Press(fast);
            Elapse(2.25);
            Require(Active.Result?.Tick == 90, "Four times speed");
            OutputFiles.Trace(Path.Combine(evidence, "boundary-4x.ndjson"), Active);
            Press(again);
            Require(Active.Id != first && !showingResults && !editing, "Retry");
            ApplyChoice(library.LateBell);
            Require(Active.Scenario.Id == "boundary", "Changes deferred during play");
            Elapse(9);
            Prepare();
            Require(Active.Scenario.Id == "late-bell", "Reserved profile");
            Press(standard);
            Require(Active.Content.Palette.TeamA == "#007C91", "Disabled MOD returns to standard");
            Press(sample);
            Require(Active.Content.Palette.TeamA == "#8150C9" && Active.Content.Lock.Packs.Length == 2, "Late Bell palette");
            await Capture("late-bell-setup");
            ShowMods();
            await Capture("mods");
            CloseOverlay();
            Press(startButton);
            Press(fast);
            Elapse(2);
            Require(Active.Tick == 80 && frame.Units[1].Known.X == 60, "Late Bell notification not yet received");
            Elapse(.5);
            Require(results.Visible && Active.Result == new Outcome(100, "score", "B", new(0, 1)) && writer == null,
                "Late Bell result saved");
            OutputFiles.Trace(Path.Combine(evidence, "late-bell.ndjson"), Active);
            OutputFiles.WriteNew(Path.Combine(evidence, "late-bell.lock.json"), JsonData.Write(Active.Content.Lock));
            await Capture("late-bell-result");
            Press(playRecord);
            timeline.Value = 80;
            Require(frame.Tick == 80 && frame.Units[1].Known.X == 60, "Replay Late Bell");
            Press(single);
            Require(frame.Tick == 81 && frame.Units[1].Known.X == 80, "Late Bell receives at tick 81");
            Press(recordsButton);
            Press(standard);
            Require(Active.Scenario.Id == "boundary" && Active.Content.Palette.TeamA == "#007C91" &&
                Active.Content.Lock.Packs.Length == 1, "Standard content restored after completing Late Bell");
            Press(startButton);
            Elapse(9);
            Require(results.Visible && Active.Result == new Outcome(90, "score", "B", new(0, 1)) && writer == null,
                "Disabling Late Bell restores standard result and duration");
            OutputFiles.Trace(Path.Combine(evidence, "boundary-restored.ndjson"), Active);
            await Capture("boundary-restored");
            Prepare();
            ShowRecords();
            Require(library.Records().Count() == 5, "Recording browser");
            await Capture("recordings");
            CloseOverlay();
            OutputFiles.WriteNew(Path.Combine(evidence, "ui.json"), JsonData.Write(new
            {
                build = Product.Build, engine = Engine.GetVersionInfo()["string"].ToString(),
                display = DisplayServer.GetName(), passed = true, checks
            }));
            GD.Print($"UI checks passed: {checks.Count}");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr(e.ToString());
            GetTree().Quit(1);
        }
    }
}
#endif
