#if DEBUG
using Godot;
using Parallax.Adapters;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Client;

internal partial class FieldDesk
{
    // Five four-second takes of the real viewer. No hidden route, future camera data or
    // simulation overrides. Sub-tick motion and offline sound use the production paths.
    internal async void CaptureExercise(string output, bool proof)
    {
        try
        {
            if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("Graphical display required");
            const int rate = 30, length = 4 * rate;
            GetWindow().Size = new(1280, 800);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Prepare(library.BuiltIn("exercise"), true);
            Expand(true, true);
            board.FreeCamera();
            board.BlockInput = true;
            var frame = new SubViewport
            {
                Size = proof ? new(960, 540) : new(1920, 1080), Disable3D = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Always
            };
            AddChild(frame);
            board.Reparent(frame, false);
            board.Position = Vector2.Zero;
            board.Size = frame.Size;
            board.SetQuality(Detail.High);
            Ui.Add(this, new TextureRect
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                Texture = frame.GetTexture(), MouseFilter = MouseFilterEnum.Ignore
            }, 0, 0, 1440, 900);
            var report = new List<object>();
            using var pcm = new FileStream(Path.Combine(output, "stereo.pcm"), FileMode.CreateNew);
            var takes = new (string Id, float Start)[] { ("A1", .32f), ("A2", .36f), ("A3", 3.4f), ("A5", 2.3f), ("A4", 13.55f) };
            var mixer = new FieldSound();
            for (int take = 0; take < takes.Length; take++)
            {
                var (id, startAt) = takes[take];
                var sample = new FieldSession(content);
                sample.Play();
                sample.Pause();
                var projection = sample.Observe(new(Perspective.All), 0);
                board.Present(projection, id, 0);
                for (int n = 0; n < length; n++)
                {
                    int i = take * length + n;
                    float tick = (startAt + n / (float)rate) * FieldScenario.TickHz;
                    while (sample.Tick < Mathf.FloorToInt(tick))
                    {
                        sample.SingleStep();
                        projection = sample.Observe(new(Perspective.All), 0);
                        board.DisplaySample(projection, 0);
                    }
                    board.DisplaySample(projection, tick - sample.Tick);
                    board.ExerciseShot(id, n / (float)(length - 1));
                    board.RenderAudio(mixer);
                    mixer.WritePcm(pcm, FieldSound.SampleRate / rate);
                    var eye = board.Rig.Position;
                    var target = board.Body(id).Origin;
                    report.Add(new { frame = i, id, tick, x = eye.X, y = eye.Y, z = eye.Z,
                        aboveGround = board.Rig.Height, subjectX = target.X, subjectY = target.Y, subjectZ = target.Z });
                    if (proof && n % 15 != 0 && n != length - 1) continue;
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var image = frame.GetTexture().GetImage();
                    if (image == null || image.IsEmpty() || image.GetSize() != frame.Size)
                        throw new IOException("Frame capture failed");
                    var shot = Path.Combine(output, $"take-{i:D4}");
                    if (image.SaveJpg(shot + ".jpg", .978f) != Error.Ok ||
                        n == 60 && image.SavePng(shot + ".png") != Error.Ok)
                        throw new IOException("Frame write failed");
                    if (i % rate == 0) GD.Print($"Exercise film {i}/{length * takes.Length}");
                }
            }
            File.WriteAllBytes(Path.Combine(output, "shots.json"), JsonData.Write(report));
            GD.Print("Exercise film complete");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr(e.ToString());
            GetTree().Quit(1);
        }
    }
}

internal partial class FieldBoard
{
    internal void ExerciseShot(string id, float t, bool arena = false)
    {
        float ease = Mathf.SmoothStep(0, 1, t);
        float u = .43f * t + .57f * ease;
        var (angle, distance, height, lift, offset, fov) = id switch
        {
            "A1" when arena => (2.43f - 1.77f * u, 3.83f, 1.54f - .26f * u, .94f, .05f, 40f),
            "A1" => (.42f + 1.7f * u, 3.46f + .48f * u, 1.17f + .54f * u, .94f, .14f, 40f),
            "A2" when arena => (-.97f - 1.03f * u, 13.45f - 1.75f * u, 2.42f + 1.15f * u, 1.28f, .44f, 39f),
            "A2" => (.66f + 1.14f * u, 12.9f - 2.5f * u, 1.72f + 1.38f * u, 1.28f, .54f, 39f),
            "A3" when arena => (-2.57f + 1.82f * u, 10.26f + 2.5f * u, 2.8f + 4.76f * ease, 1.21f, .16f, 40f),
            "A3" => (2.57f - 1.82f * u, 10.26f + 3.5f * u, 2.8f + 4.76f * ease, 1.21f, .16f, 40f),
            "A5" => (2.57f - 1.61f * u, 34.4f + 2.55f * u, 5.17f + 5.6f * u, 3.31f, -.39f, 39f),
            _ => (2.53f + .36f * u, 19.77f - 2.6f * u, 4.35f + 8.51f * ease, .42f, .21f, 37f)
        };
        var model = Body(id);
        var center = model.Origin;
        var forward = id == "A4" ? Vector3.Right : (model.Basis.X with { Y = 0 }).Normalized();
        var eye = center + forward.Rotated(Vector3.Up, -angle) * distance + Vector3.Up * height;
        eye.Y = Mathf.Max(eye.Y, terrain.Height(eye.X, eye.Z) + .68f);
        var target = center + Vector3.Up * lift + forward * offset;
        if (arena) eye = CoastSettlements.FrameAboveRoofs(terrain, target, eye);
        Rig.Shot(eye, target, fov);
        DrawScene();
    }
}
#endif
