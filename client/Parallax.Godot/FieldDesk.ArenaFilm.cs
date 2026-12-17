#if DEBUG
using Godot;
using Parallax.Adapters;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Client;

internal partial class FieldDesk
{
    // Short cuts of the real fitting room and one uninterrupted simulation. Only the viewing clock is controlled.
    internal async void CaptureArena(string output, bool proof)
    {
        try
        {
            if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("A desktop is required.");
            const int rate = 30, frames = 114;
            GetWindow().Size = new(1280, 800);
            GetWindow().Position = new(38, 82);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            board.SetQuality(Detail.High);
            var mixer = new FieldSound();
            using var pcm = new FileStream(Path.Combine(output, "stereo.pcm"), FileMode.CreateNew);
            var shots = new List<object>();
            int frame = 0;
            async Task Capture(string subject, int n, int count)
            {
                bool save = !proof || n % 15 == 0 || n == count - 1;
                bool following = subject is not ("preview" or "result");
                var camera = following ? board.Rig.Position : Vector3.Zero;
                var center = following ? board.Body(subject).Origin : Vector3.Zero;
                shots.Add(new
                {
                    frame, subject, game.Tick, round = game.Tick / ArenaReferee.Period, save,
                    camera = new[] { camera.X, camera.Y, camera.Z }, center = new[] { center.X, center.Y, center.Z }
                });
                mixer.WritePcm(pcm, FieldSound.SampleRate / rate);
                if (save)
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var image = GetViewport().GetTexture().GetImage();
                    if (image == null || image.GetSize() != new Vector2I(1280, 800) ||
                        image.SaveJpg(Path.Combine(output, $"take-{frame:D4}.jpg"), .978f) != Error.Ok)
                        throw new IOException("Capture failed.");
                }
                if (frame % 60 == 0) GD.Print($"Arena viewer {frame}/720");
                frame++;
            }
            SetupTab(1);
            SetupEquipment();
            gearCargoTab.EmitSignal(BaseButton.SignalName.Pressed);
            gearCargoPreview.EmitSignal(BaseButton.SignalName.Pressed);
            for (int i = 0; i < 2; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            for (int i = 0; i < 90; i++)
            {
                float t = i / 89f;
                modelView.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseMotion
                {
                    ButtonMask = MouseButtonMask.Left,
                    Relative = new Vector2(1.56f * Mathf.Sin(Mathf.Pi * t), .14f * Mathf.Sin(Mathf.Pi * t))
                });
                await Capture("preview", i, 90);
            }
            DismissPreview();
            CloseDialog();
            Start();
            SetFocusLabels(true);
            var takes = new (string Unit, int Tick)[] { ("A1", 13), ("A2", 53), ("A3", 101), ("A5", 431), ("A4", 539) };
            foreach (var (subject, startAt) in takes)
            {
                Select(subject);
                for (int n = 0; n < frames; n++)
                {
                    float tick = startAt + n * FieldScenario.TickHz / (float)rate;
                    int whole = Mathf.FloorToInt(tick);
                    bool advanced = game.Tick < whole;
                    while (game.Tick < whole && game.Result == null)
                    {
                        game.Advance(TimeSpan.FromMilliseconds(100));
                        board.DisplaySample(game.Observe(new(Perspective.All), 0), 0, subject);
                    }
                    if (game.Tick != whole) throw new InvalidOperationException("Match ended before final take.");
                    if (advanced) Refresh();
                    board.DisplaySample(view, tick - whole, subject);
                    board.ExerciseShot(subject, n / (float)(frames - 1), true);
                    board.RenderAudio(mixer);
                    await Capture(subject, n, frames);
                }
            }
            game.Finish();
            Arrived();
            if (saved == null) throw new InvalidOperationException("Recording was not saved.");
            for (int i = 0; i < 60; i++) await Capture("result", i, 60);
            OutputFiles.WriteNew(Path.Combine(output, "shots.json"), JsonData.Write(shots));
            GD.Print("Arena footage complete");
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr(e.ToString()); GetTree().Quit(1); }
    }
}
#endif
