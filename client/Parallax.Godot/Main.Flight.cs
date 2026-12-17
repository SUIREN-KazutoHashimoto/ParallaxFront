#if DEBUG
using Godot;
using Parallax.App;
using Parallax.Core;

namespace Parallax.Client;

public partial class Main
{
    // This records actual rendered frames. Neither the camera nor sample timing feeds the rules.
    private async void CaptureFlight(string output)
    {
        try
        {
            if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("Graphical display required");
            const int rate = 30;
            GetWindow().Size = new(1280, 800);
            GetWindow().Position = new(38, 82);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var game = new MatchSession(setup.Content);
            game.Finish();
            var playback = game.Replay();
            Enter(playback);
            Expand(true, true);
            board.BlockInput = true;
            var all = new Audience(Perspective.All);
            const int frames = 15 * rate;
            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)rate;
                // The sequence is deliberately in slow motion, then holds on the final board.
                float progress = Mathf.Clamp((t - .75f) / 13f, 0, 1);
                float tick = progress * playback.LastTick;
                int previous = Mathf.FloorToInt(tick);
                playback.Seek(previous);
                var a = playback.Observe(all);
                playback.Seek(Math.Min(previous + 1, playback.LastTick));
                var b = playback.Observe(all);
                board.SampleFlight(a, b, tick - previous, t);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage();
                if (image == null || image.IsEmpty() ||
                    image.SavePng(Path.Combine(output, $"flight-{i:D4}.png")) != Error.Ok)
                    throw new IOException("Could not capture the current frame.");
                if (i % rate == 0) GD.Print($"Flight {i}/{frames}");
            }
            GD.Print($"Recorded {frames} rendered frames");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr(e.ToString());
            GetTree().Quit(1);
        }
    }
}

internal partial class BoardView
{
    internal void SampleFlight(Observation a, Observation b, float fraction, float time)
    {
        Present(a, null, true, false);
        animationTime = (a.Tick + (b.Tick - a.Tick) * fraction) / MarkerBoard.TickHz;
        Vector3 car = default, plane = default;
        foreach (var u in a.Units)
        {
            var next = b.Units.Single(v => v.Self.Id == u.Self.Id);
            float x = Mathf.Lerp(u.Self.X, next.Self.X, fraction) * Landscape.Scale;
            PositionModel(u, x);
            if (u.Self.Layer == Layer.Air) plane = pieces[u.Self.Id].Position;
            else car = pieces[u.Self.Id].Position;
        }
        // Travel along the road before lifting through the altitude of the second observer.
        float arc = Mathf.SmoothStep(0, 4, time);
        float rise = Mathf.SmoothStep(4, 8, time);
        float over = Mathf.SmoothStep(9, 15, time);
        var low = car + new Vector3(-8.7f, 1.04f, 4.12f).Lerp(new(-8.4f, 3.25f, 2.94f), arc);
        var high = plane + new Vector3(-13, 6.1f, 5.8f);
        var position = low.Lerp(high, rise);
        var focus = (car + new Vector3(1.85f, 1.4f, 0)).Lerp(plane + Vector3.Right * 1.3f, rise);
        position = position.Lerp(new(152, 306, terrain.RoadZ + 162), over);
        focus = focus.Lerp(new(202, 8, terrain.RoadZ), over);
        Rig.Shot(position, focus, Mathf.Lerp(53, 59, over));
        DrawScene();
    }
}
#endif
