using Godot;
using Parallax.App;
using Stopwatch = System.Diagnostics.Stopwatch;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Client;

internal partial class FieldDesk
{
    // This preview is offered only when entering the installed integrated preset from the front page.
    // It owns its session, never enters the recording path, and supplies only projected views to the board.
    private const float FlightLength = 24;
    private sealed class Tour
    {
        private readonly FieldSession sample;
        private readonly Audience audience = new(Perspective.All);
        private SurveyView projection;
        public float Time { get; private set; }
        public bool Paused;
        public long LastFrame;

        public Tour(FieldContent sampleContent)
        {
            sample = new FieldSession(sampleContent);
            sample.Play();
            sample.Pause();
            projection = sample.Observe(audience, 0);
            LastFrame = Stopwatch.GetTimestamp();
        }

        internal float Display(FieldBoard target, float seconds, bool guided)
        {
            Time = Mathf.Clamp(seconds, 0, FlightLength);
            float tick = 54.5f + Time * FieldScenario.TickHz * .5f;
            int whole = Mathf.FloorToInt(tick);
            if (sample.Tick == 0) target.DisplaySample(projection, 0);
            while (sample.Tick < whole && sample.Result == null)
            {
                sample.SingleStep();
                projection = sample.Observe(audience, 0);
                target.DisplaySample(projection, 0);
            }
            target.DisplaySample(projection, tick - whole);
            if (guided) target.FlightPath(Time);
            return tick;
        }
    }

    private Tour? tour;

    internal void StartFlight()
    {
        GetViewport().GuiReleaseFocus();
        board.EndLook();
        Expand(true, true);
        tour = new Tour(content);
        board.StopFlightSound();
        tour.Display(board, 0, true);
        board.FlightAudio = true;
        strip.Visible = true;
        FlightInfo();
        tour.LastFrame = Stopwatch.GetTimestamp();
    }

    private void FlightInfo()
    {
        if (tour == null) return;
        string action = tour.Time >= FlightLength ? "終了" : tour.Paused ? "停止中" :
            board.Rig.Mode == CameraMode.Guided ? "体験飛行" : "自由操作";
        strip.Text = $"{action}   {tour.Time:00.0} / 24 s     AGL {board.Rig.Clearance} m      WASD  移動    Q / E  上下    右ドラッグ  見回す    Space  停止・再開    V  最初から    H  表示    Esc  広域マップ";
    }

    private void RunFlight()
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = Stopwatch.GetElapsedTime(tour!.LastFrame, now).TotalSeconds;
        tour.LastFrame = now;
        if (!GetWindow().HasFocus() || tour.Paused) return;
        AdvanceFlight((float)elapsed);
    }

    private void AdvanceFlight(float delta)
    {
        if (tour == null || tour.Paused) return;
        tour.Display(board, tour.Time + delta, board.Rig.Mode == CameraMode.Guided);
        if (tour.Time >= FlightLength)
        {
            tour.Paused = true;
            board.StopFlightSound();
            if (board.Rig.Mode == CameraMode.Guided) board.FreeCamera();
        }
        FlightInfo();
    }

    private void FlightControl(Key key)
    {
        switch (key)
        {
            case Key.Escape:
                tour = null;
                board.StopFlightSound();
                board.EndLook();
                Expand(false);
                board.Overview();
                Refresh();
                break;
            case Key.Tab:
            case Key.H: strip.Visible = !strip.Visible; break;
            case Key.Home: board.Overview(); break;
            case Key.R: board.VisitSample(false); break;
            case Key.F: if (board.Following) board.FreeCamera(); else board.VisitSample(true); break;
            case Key.V: StartFlight(); break;
            case Key.Space:
                if (tour!.Time >= FlightLength) { StartFlight(); return; }
                tour.Paused = !tour.Paused;
                if (tour.Paused) board.StopFlightSound();
                else board.FlightAudio = true;
                tour.LastFrame = Stopwatch.GetTimestamp();
                FlightInfo();
                break;
        }
    }

#if DEBUG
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
            var sequence = new Tour(content);
            Expand(true, true);
            board.BlockInput = true;
            // Keep the actual camera and its lens pass at native resolution, regardless
            // of the desktop size, window border or UI scaling on the capture machine.
            var frame = new SubViewport
            {
                Size = new Vector2I(1920, 1080), Disable3D = true,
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
            var mixer = new FieldSound();
            var report = new List<object>();
            using var pcm = new FileStream(Path.Combine(output, "stereo.pcm"), FileMode.CreateNew);
            int savedCount = 0;
            for (int i = 0; i < frames; i++)
            {
                float t = i / (float)rate;
                float tick = sequence.Display(board, t, true);
                board.RenderAudio(mixer);
                mixer.WritePcm(pcm, FieldSound.SampleRate / rate);
                var point = board.Rig.Position;
                report.Add(new { frame = i, tick, x = point.X, y = point.Y, z = point.Z, aboveGround = board.Rig.Height,
                    heading = board.Rig.Heading });
                if (stills && i % (rate / 2) != 0 && i != frames - 1) continue;
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = frame.GetTexture().GetImage();
                if (image == null || image.IsEmpty() || image.GetSize() != frame.Size ||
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
#endif
}

internal partial class FieldBoard
{
    internal bool FlightAudio { get; set; }
    internal void StopFlightSound() { FlightAudio = false; Audio.Stop(); }
    internal Transform3D Body(string id) => actors[id].Model.Transform;
    private static string SampleSubject(long tick) => tick < 115 ? "A1" : "A3";

    internal void VisitSample(bool follow)
    {
        if (view == null) return;
        // A paused tour can have a previous subject pinned even after the route reached the water.
        selected = SampleSubject(view.Tick);
        Visit(follow);
    }

    internal void DisplaySample(SurveyView sample, float fraction, string? subject = null)
    {
        string focus = subject ?? (Following && selected != null ? selected : SampleSubject(sample.Tick));
        Present(sample, focus, 1);
        rate = 0;
        elapsed = (sample.Tick + fraction) / (double)FieldScenario.TickHz;
        foreach (var actor in actors.Values)
            if (actor.Model.Visible) Pose(actor);
        DrawScene();
    }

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
