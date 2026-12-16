#if DEBUG
using Godot;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Client;

internal partial class FieldDesk
{
    // A single continuous take from the original 3D scene. No screen-space motion or generated frames.
    internal async void CaptureFlight(string output, bool stills)
    {
        try
        {
            if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("Graphical display required");
            const int rate = 30, frames = rate * 24;
            GetWindow().Size = new(1280, 800);
            GetWindow().Position = new(38, 82);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var sample = new FieldSession(content);
            sample.Play();
            sample.Pause();
            Expand(true, true);
            board.BlockInput = true;
            board.SetQuality(Detail.High);
            var all = new Audience(Perspective.All);
            var mixer = new FieldSound();
            var report = new List<object>();
            using var pcm = new FileStream(Path.Combine(output, "stereo.pcm"), FileMode.CreateNew);
            var projected = sample.Observe(all, 0);
            board.DisplaySample(projected, 0);
            int savedCount = 0;
            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)rate;
                float tick = 54.5f + t * FieldScenario.TickHz * .5f;
                int whole = Mathf.FloorToInt(tick);
                while (sample.Tick < whole)
                {
                    sample.SingleStep();
                    projected = sample.Observe(all, 0);
                    board.DisplaySample(projected, 0);
                }
                board.DisplaySample(projected, tick - whole);
                board.FlightPath(t);
                board.RenderAudio(mixer);
                mixer.WritePcm(pcm, FieldSound.SampleRate / rate);
                var point = board.Rig.Position;
                report.Add(new { frame = i, tick, x = point.X, y = point.Y, z = point.Z, aboveGround = board.Rig.Height,
                    heading = board.Rig.Heading });
                if (stills && i % (rate / 2) != 0 && i != frames - 1) continue;
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage();
                if (image == null || image.IsEmpty() ||
                    image.SavePng(Path.Combine(output, $"flight-{i:D4}.png")) != Error.Ok)
                    throw new IOException("Could not capture the current frame.");
                savedCount++;
                if (i % rate == 0) GD.Print($"Flight {i}/{frames}");
            }
            File.WriteAllBytes(Path.Combine(output, "camera.json"), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(report));
            GD.Print($"Recorded {savedCount} rendered frames");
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
    internal void FlightPath(float t)
    {
        // Move alongside A1, ease up over the strait, then descend astern of A3.
        Vector3 Polar(float yaw, float radius) => new Vector3(Mathf.Cos(yaw), 0, Mathf.Sin(yaw)) * radius;
        float Blend(float a, float b) => Mathf.SmoothStep(a, b, t);
        float arc = Blend(0, 6.15f);
        float climb = Mathf.Pow(Blend(4.4f, 12.08f), 2.13f);
        float cross = 1 - Mathf.Pow(1 - Blend(12.08f, 20.1f), 2.31f);
        var car = Body("A1").Origin;
        var low = car + Polar(.23f + 1.94f * arc, 8.63f + 2.33f * arc);
        float ground = terrain.Height(low.X, low.Z);
        low.Y = Mathf.Lerp(ground + .45f, car.Y + 3.75f, Blend(0, 3.6f)) + 17 * Blend(2.9f, 6.55f);
        var focus = car + Vector3.Up * 1.15f;
        var center = new Vector3(376, terrain.Sea, 248);
        var high = center + new Vector3(0, 682, 156);
        var boat = Body("A3").Origin;
        var sea = boat + Polar(-2.81f + 1.06f * Blend(16.2f, 25.5f), 19 - 5.7f * Blend(18, 24));
        sea.Y += 2.14f + 16 * (1 - Blend(17, 22.9f));
        var eye = low.Lerp(high, climb).Lerp(sea, cross);
        focus = focus.Lerp(center, climb).Lerp(boat + Vector3.Up * 1.39f, cross);
        Rig.Shot(eye, focus, 50.5f + 4 * climb - 6 * cross);
        DrawScene();
    }
}
#endif
