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
    private async Task CheckCamera(Action<bool, string> check, Func<string, Task> shot)
    {
        void CameraInput(Key key, bool store = false, bool glide = false) =>
            _UnhandledKeyInput(new InputEventKey { Pressed = true, Keycode = key, CtrlPressed = store, ShiftPressed = glide });
        var rig = board.Rig;
        var initial = JsonData.Text(game.State);
        Expand(true, true);
        Select("A1");
        CameraInput(Key.R);
        CameraInput(Key.G, glide: true);
        check(rig.Gliding && rig.AdvanceView(10) && rig.Mode == CameraMode.Surface &&
            Mathf.Abs(rig.Height - 1.65f) < .003f, "Shift G glides down to eye level and holds clearance");
        CameraInput(Key.G);
        CameraInput(Key.G);
        check(rig.Mode == CameraMode.Surface && Mathf.Abs(rig.Height - 1.65f) < .003f, "G starts at eye level");
        for (int i = 0; i < 10; i++) rig.Move(Vector3.Down, .1, false, false);
        board.Zoom(1);
        check(Mathf.Abs(rig.Height - .45f) < .003f && rig.Clearance == "0.45", "Skim shows the exact lower limit");
        await shot("field-low");
        board.CheckLowView("A1", check);
        board.CheckGroundAngles(Draft, check);
        var mark = rig.Position;
        CameraInput(Key.Key5, true);
        toast.Visible = false;
        rig.Look(new(13, -140));
        float error = 0;
        for (int i = 0; i < 80; i++)
        {
            rig.Move(Vector3.Back, .1, false, false);
            error = Mathf.Max(error, Mathf.Abs(rig.Height - .45f));
        }
        check(mark.DistanceTo(rig.Position) > 55 && error < .002f, "Maintain clearance across hills looking up");
        CameraInput(Key.G);
        check(rig.Mode == CameraMode.Free, "G releases ground lock");
        CameraInput(Key.G);
        CameraInput(Key.Key5);
        check(mark.DistanceTo(rig.Position) < .002f && rig.Mode == CameraMode.Surface && game.Tick == 0,
            "Recall the saved ground lock instead of the current eye height without moving the clock");
        rig.Move(Vector3.Right, .1, false, false);
        check(rig.Position.DistanceTo(mark) > .8f && Mathf.Abs(rig.Height - .45f) < .002f,
            "Moving after instant recall follows the new ground at the stored clearance");
        Select("A4");
        board.Visit(true);
        check(board.Underwater, "Start a dive from follow camera");
        CameraInput(Key.G);
        check(!board.Underwater && Mathf.Abs(rig.Height - 1.65f) < .003f, "Skim rises above the sea surface");
        CameraInput(Key.G);
        var waterline = new Vector3(rig.Position.X, rig.Position.Y - 1.66f, rig.Position.Z);
        rig.Shot(waterline, waterline + Vector3.Forward, 55);
        board.FreeCamera();
        check(board.Underwater && rig.Height >= .449f, "One centimetre underwater uses seabed clearance");
        rig.Shot(waterline + .02f * Vector3.Up, waterline + Vector3.Forward, 55);
        board.FreeCamera();
        check(!board.Underwater && Mathf.Abs(rig.Height - .01f) < .003f, "One centimetre above uses sea clearance");
        for (int i = 0; i < 4; i++) rig.Move(Vector3.Down, .1, false, false);
        board.FreeCamera();
        check(board.Underwater && rig.Height > .449f, "Free dive after releasing surface lock");
        CameraInput(Key.Key5);
        check(!board.Underwater, "Recall switches back to atmosphere");
        CameraInput(Key.G);
        for (int i = 0; i < 46; i++) rig.Move(Vector3.Up, .1, true, false);
        rig.Look(new(0, 800));
        board.FreeCamera();
        check(rig.Height > 900 && JsonData.Text(game.State) == initial, "Continuous ascent to high altitude over unchanged terrain");
        await shot("field-high");
        var high = rig.Position;
        CameraInput(Key.Key6, true);
        toast.Visible = false;
        CameraInput(Key.Key5, glide: true);
        check(rig.Gliding && rig.Position.DistanceTo(high) < .002f, "Begin at the current orientation and height");
        float closest = float.MaxValue;
        int steps = 0;
        while (rig.AdvanceView(1d / 60) && steps < 600)
        {
            closest = Mathf.Min(closest, rig.Height);
            steps++;
        }
        check(steps is > 240 and < 600 && closest >= .449f && rig.Position.DistanceTo(mark) < .002f &&
            !rig.Gliding && rig.Mode == CameraMode.Surface && game.Tick == 0,
            "Smooth descent returns to the saved low angle and ground lock without crossing terrain or playing");
        rig.Move(Vector3.Left, .1, false, false);
        check(rig.Position.DistanceTo(mark) > .8f && Mathf.Abs(rig.Height - .45f) < .002f,
            "Moving after glide recall follows the new ground at the stored clearance");
        CameraInput(Key.Key5);
        CameraInput(Key.Key6, glide: true);
        rig.AdvanceView(1.75);
        check(rig.Gliding && rig.Height > 1.65f && rig.Height < high.Y, "Ease into ascent");
        rig.Look(new(1, 0));
        check(!rig.Gliding && !rig.AdvanceView(1), "Mouse look takes over from a glide immediately");

        Select("A1");
        CameraInput(Key.Home, glide: true);
        check(rig.Gliding && rig.AdvanceView(10) && rig.Mode == CameraMode.Overview && rig.Height > 600,
            "Shift Home pulls back to overview");
        CameraInput(Key.R, glide: true);
        check(rig.Gliding && rig.AdvanceView(10) && rig.Mode == CameraMode.Free && rig.Height < 20,
            "Shift R eases towards the selected unit");

        // Drive the live input path with monotonic timestamps, independent of actual renderer speed.
        static long At(int tenths) => tenths * System.Diagnostics.Stopwatch.Frequency / 10;
        CameraInput(Key.Key5);
        CameraInput(Key.Key6, glide: true);
        for (int i = 0; i <= 30; i += 5) rig.Process(At(i), default);
        var midway = rig.Position;
        board.BlockInput = true;
        board.BlockInput = false;
        rig.Process(At(40), default);
        check(rig.Gliding && midway.Y > mark.Y + 1 && rig.Position.DistanceTo(midway) < .002f,
            "Suspending input holds the glide until an active frame resumes the clock");
        rig.Process(At(400), default);
        check(rig.Gliding && rig.Position.DistanceTo(midway) < .002f, "Discard an exceptionally long frame");
        for (int i = 405; i <= 460; i += 5) rig.Process(At(i), default);
        check(!rig.Gliding && rig.Position.DistanceTo(high) < .002f && game.Tick == 0,
            "Two frames per second still complete the climb within nine active seconds");
        CameraInput(Key.Key5);
        CameraInput(Key.Key6, glide: true);
        rig.AdvanceView(2);
        var afterTwoSeconds = rig.Position;
        CameraInput(Key.Key5);
        CameraInput(Key.Key6, glide: true);
        for (int i = 0; i <= 60; i += 20) rig.Process(At(i), default);
        check(rig.Gliding && rig.Position.DistanceTo(afterTwoSeconds) < .002f && rig.Position.Y > mark.Y + 1,
            "After an isolated stall a sustained half-fps display advances by one second per frame");

        (Vector3 Eye, float Bearing) Hold(int interval)
        {
            CameraInput(Key.Key5);
            rig.SuspendInput();
            var controls = new FieldCamera.Controls(Vector3.Up, Vector2.Right);
            for (int i = 0; i <= 20; i += interval) rig.Process(At(i), controls);
            return (rig.Position, rig.Heading);
        }
        var steady = Hold(1);
        var slow = Hold(5);
        check(slow.Eye.Y > mark.Y + 25 && slow.Eye.DistanceTo(steady.Eye) < .002f &&
            Mathf.Abs(slow.Bearing - steady.Bearing) < .002f, "Held climb and keyboard look agree at 2 and 10 fps");
        rig.Process(At(25), default);
        var stopped = rig.Position;
        rig.Process(At(35), new FieldCamera.Controls(Vector3.Right, Vector2.Zero));
        check(stopped == slow.Eye && rig.Position.DistanceTo(stopped) is > .01f and < 5 &&
            JsonData.Text(game.State) == initial, "Release stops motion and a new press does not inherit a slow frame");
        rig.SuspendInput();
        CameraInput(Key.R);

        // Sample consecutive observed states at fractions of an interval. Production rendering follows
        // this same path, with the actual elapsed game time supplied by _Process.
        var sample = new FieldSession(content);
        sample.Play();
        sample.Pause();
        for (int tick = 0; tick <= 62; tick++)
        {
            if (tick != 0) sample.SingleStep();
            board.DisplaySample(sample.Observe(new Audience(Perspective.All), 0), .5f);
            if (tick == 12)
            {
                board.LookAtVehicle("A3", new(-14, 6, 9), 51);
                check(board.HasWake("A3"), "Boat leaves moving foam");
                await shot("wake");
            }
            if (tick is 16 or 17 or 25 or 33)
                check(board.Wash("A3") > .95f, $"Uninterrupted foam across a moving waypoint at T{tick}");
            if (tick == 40)
            {
                check(sample.State.Units.Single(u => u.Id == "A2").Position == sample.State.Units.Single(u => u.Id == "B2").Position &&
                    board.Body("A2").Origin.DistanceTo(board.Body("B2").Origin) > 3f, "Separate two displayed aircraft at a shared stop");
            }
            if (tick == 42)
            {
                board.LookAtVehicle("A2", new(7, 5, -15), 48);
                check(Mathf.Abs(board.Body("A2").Basis.Z.Y) > .10f, "Aircraft banks when changing direction");
                await shot("bank");
            }
            if (tick == 56)
            {
                board.LookAtVehicle("A1", new(7, 1.55f, 4.4f), 49);
                check(board.WheelGap("A1") < .10f, "Tyres follow triangulated terrain");
                var tripod = (rig.Position, rig.Height, rig.Heading, rig.ZoomLevel);
                await shot("truck");
                CameraInput(Key.F2);
                toast.Visible = false;
                check(board.Quality == Detail.High, "Use high antialiasing");
                await shot("detailed");
                CameraInput(Key.F2);
                toast.Visible = false;
                check(board.Quality == Detail.Light, "Low-overhead world keeps its HUD resolution");
                check(tripod == (rig.Position, rig.Height, rig.Heading, rig.ZoomLevel),
                    "Identical lens, position and terrain height at lower resolution");
                await shot("light");
                CameraInput(Key.F2);
                toast.Visible = false;
                check(board.Quality == Detail.Standard, "Restore the original rendering preset");
            }
        }
        CheckSound(check);
        board.BeginAudio();
        check(board.AudioActive, "Live stereo stream starts and can push samples");
        CameraInput(Key.M);
        check(!board.AudioActive, "M discards the live queue immediately");
        CameraInput(Key.M);
        toast.Visible = false;
        board.BeginAudio();
        check(board.AudioActive, "Sound can restart after mute");
        var scoped = sample.Observe(new Audience(Perspective.Unit, "A1"));
        board.Present(scoped, "A1", 0);
        check(!board.AudioActive, "No queued sound after changing observer");
        check(board.VisibleIds.SequenceEqual(["A1"]) && !board.HasWake("A3"),
            "Remove the wake with the hidden actor");
        board.Present(sample.Observe(new Audience(Perspective.All), 0), "A1", 1);
        check(board.VisibleIds.Contains("A3") && board.Wash("A3") == 0,
            "Restoring the full view never carries over foam from another perspective");
        board.Overview();
        Select("A1");
        board.Visit(false);
        check(JsonData.Text(game.State) == initial, "Camera and motion effects never feed the simulation");
        Expand(false);
        board.Overview();
        var start = content;
        foreach (var (hour, weather, name) in new[] { (12, "rain", "rain"), (5, "clear", "night"), (18, "haze", "dusk") })
        {
            Prepare(start.Edit(start.Draft with { Environment = new Lighting(hour, weather) }), true);
            Expand(true, true);
            board.LookAtVehicle("A3", new(-12, 3.4f, 8), 57);
            check(!board.Underwater && JsonData.Text(game.State) == initial, name + " only changes the presentation");
            await shot(name);
            if (weather == "rain" || name == "night")
            {
                var storm = new FieldSession(content);
                storm.Play();
                storm.Pause();
                for (int t = 1; t <= 56; t++)
                {
                    storm.SingleStep();
                    board.DisplaySample(storm.Observe(new Audience(Perspective.All), 0), .5f);
                }
                board.LookAtVehicle("A1", new(7, 1.55f, 4.4f), 49);
                await shot(name + "-ground");
                if (name == "night")
                {
                    check(board.Headlights > 0, "Only nearby road vehicles light the ground");
                    board.Present(storm.Observe(new Audience(Perspective.Unit, "A2")), "A2", 0);
                    check(board.Headlights == 0, "No lingering light from unshown traffic");
                }
            }
        }
        Prepare(start, true);
    }

    private async Task CheckTour(Action<bool, string> check, Func<string, Task> shot)
    {
        var before = JsonData.Text(game.State);
        var originalId = game.Id;
        void Keypress(Key key) => _UnhandledKeyInput(new InputEventKey { Keycode = key, Pressed = true });
        var rig = board.Rig;
        StartFlight();
        check(tour != null && board.Clean && expanded && strip.Visible && board.FlightAudio &&
            rig.Mode == CameraMode.Guided && Mathf.Abs(rig.Height - .45f) < .002f, "Guided spectator entry");
        await shot("tour-entry");
        Keypress(Key.Space);
        foreach (var window in new[] { new Vector2I(1280, 720), new Vector2I(960, 720), new Vector2I(1280, 800) })
        {
            GetWindow().Size = window;
            await shot($"tour-{window.X}x{window.Y}");
            var extent = GetViewport().GetVisibleRect().Size;
            check(board.Size.DistanceTo(extent) <= 1 && board.GetGlobalTransformWithCanvas().Origin.Length() <= 1 &&
                Math.Abs(board.Size.X / board.Size.Y - window.X / (float)window.Y) < .005f &&
                Mathf.Abs(rig.Height - .45f) < .002f, $"Full viewing area on {window.X}x{window.Y}");
        }
        AdvanceFlight(3);
        check(tour!.Time == 0 && !board.FlightAudio && !board.AudioActive, "Pause the preview and drop queued audio");
        Keypress(Key.Space);
        AdvanceFlight(12.08f);
        check(rig.Height > 660 && board.Displayed?.Tick == 114, "Flight across the channel");
        await shot("tour-high");
        Keypress(Key.H);
        rig.Look(new(18, 12));
        rig.Move(Vector3.Right, .08, false, false);
        var free = rig.Position;
        AdvanceFlight(.6f);
        check(rig.Mode == CameraMode.Free && rig.Position == free && !strip.Visible && board.Displayed?.Tick == 117,
            "Movement releases the guided camera without stopping the preview");
        Keypress(Key.V);
        check(rig.Mode == CameraMode.Guided && board.Displayed?.Tick == 54 && strip.Visible,
            "V restarts the preview at ground level");
        Keypress(Key.F);
        AdvanceFlight(20);
        check(board.Following && rig.Position.DistanceTo(board.Body("A1").Origin) < 23,
            "Keep the tracked vehicle while crossing the channel");
        Keypress(Key.Space);
        Keypress(Key.F);
        Keypress(Key.F);
        check(board.Following && rig.Position.DistanceTo(board.Body("A3").Origin) < 23,
            "Restart tracking at the boat even when the second half is paused");
        Keypress(Key.F);
        Keypress(Key.Space);
        Keypress(Key.F);
        check(board.Following, "Switch to the ship during the final descent");
        AdvanceFlight(6);
        check(tour!.Paused && tour.Time == 24 && !board.FlightAudio && board.Displayed?.Tick == 174,
            "At the end, keep controls available without recording");
        await shot("tour-end");
        Keypress(Key.Escape);
        check(tour == null && !board.Clean && !expanded && !strip.Visible && !board.Following &&
            originalId == game.Id && game.Status == Progress.Ready && game.Tick == 0 && board.Displayed?.Tick == 0 &&
            JsonData.Text(game.State) == before && saved == null && writer == null,
            "Leaving the sample returns to the original ready session, without a recording or a changed clock");
    }

    private async Task CheckLargeField(Action<Button> press, Action<bool, string> check, Func<string, Task> shot)
    {
        var original = content;
        settings["width"].Text = settings["depth"].Text = "128";
        settings["count"].Text = "256";
        Generate(null);
        check(Draft.Map.Width == 128 && Draft.Map.Depth == 128 && board.VisibleIds.Length == 512,
            "Large field places 512 projected models");
        check(board.Rig.Height > 2600, "Overview fits the complete 128 by 128 map");
        await shot("large-overview");
        board.CheckCameraLimits(Draft, check);
        check(board.CrowdCount is > 400 and < 512 && board.CrowdPins is > 0 and < 32 && board.Named("A1"),
            "Combine distant pins, keeping the current selection legible");
        press(start);
        game.Advance(TimeSpan.FromSeconds(1.1));
        Arrived();
        press(toggle);
        Select("A1");
        press(audienceButtons[2]);
        board.Visit(true);
        check(board.VisibleIds.SequenceEqual(["A1"]) && board.Following && game.Tick == 11,
            "One observer while the large field is paused");
        await shot("large-low");
        check(board.CrowdCount == 0 && board.CrowdPins == 0 && board.Named("A1"),
            "An individual perspective retains no counters or pins for hidden units");
        press(audienceButtons[0]);
        check(board.VisibleIds.Length == 512, "Restoring the large world does not lose distant models");
        game.Finish();
        Arrived();
        check(game.Result == new SurveyResult(121, "score", "B") && game.State.Teams[0].Score == 7 &&
            game.State.Teams[1].Score == 9, "Large field ends at T121 with B ahead by two points");
        check(saved != null && FieldRecording.Verify(saved).Result == game.Result,
            "Large GUI match completes and independently replays");
        CloseDialog();
        Prepare(original, true);
    }

    private void CheckSound(Action<bool, string> check)
    {
        using var bytes = new MemoryStream();
        var mix = new FieldSound();
        const int count = FieldSound.SampleRate / 5;
        byte[] Capture()
        {
            bytes.SetLength(0);
            mix.WritePcm(bytes, count);
            return bytes.ToArray();
        }
        board.RenderAudio(mix);
        var stereo = Capture();
        check(stereo.Length == count * 4 && stereo.Any(b => b != 0), "Camera stereo 48 kHz, 16 bits");
        mix.Stop();
        check(Capture().All(b => b == 0), "No buffered sound after stopping");
        board.RenderAudio(mix);
        bytes.SetLength(0);
        mix.WritePcm(bytes, 733);
        mix.WritePcm(bytes, count - 733);
        check(stereo.SequenceEqual(bytes.ToArray()), "Sound deterministic across block sizes");
        mix.Volume = 0;
        board.RenderAudio(mix);
        check(Capture().All(b => b == 0), "Mute silences all sources");
        mix.Volume = 1;
        long Power(byte[] samples, int channel)
        {
            long sum = 0;
            for (int i = channel * 2; i < samples.Length; i += 4)
            {
                int value = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(samples.AsSpan(i, 2));
                sum += value * value;
            }
            return sum;
        }
        byte[] Render(float x, bool rain = false)
        {
            mix.Stop();
            mix.Update(Transform3D.Identity, 1.65f, null, false, rain, [("ground", Vector3.Right * x, true)]);
            return Capture();
        }
        var left = Render(-4);
        var right = Render(4);
        var far = Render(120);
        check(Power(left, 0) > 3 * Power(left, 1) && Power(right, 1) > 3 * Power(right, 0),
            "Sound pan follows the listener");
        check(Power(left, 0) > 4 * Power(far, 0) && Power(Render(120, true), 0) > Power(far, 0),
            "Distance attenuation and weather ambience");
    }
}

internal partial class FieldBoard
{
    internal void CheckGroundAngles(FieldScenario scenario, Action<bool, string> check)
    {
        // Exercise the same R, G, Q sequence from every ground stop, independently of
        // the roster. Sample four headings for each stop, including shorelines.
        var lens = new Camera3D();
        scene.AddChild(lens);
        try
        {
            var probe = new FieldCamera(lens);
            probe.Setup(terrain, true);
            var map = scenario.Map;
            int attempts = 0, framed = 0, clear = 0;
            for (int i = 0; i < map.Heights.Length; i++)
            {
                if (!scenario.Regions.Ground[i]) continue;
                var origin = terrain.At(new(i % map.Width, map.Heights[i], i / map.Width));
                for (int h = 0; h < 4; h++)
                {
                    attempts++;
                    probe.Visit(new(new Basis(Vector3.Up, h * Mathf.Pi / 2), origin), "ground", false);
                    probe.Skim();
                    for (int j = 0; j < 2; j++) probe.Move(Vector3.Down, .1, false, false);
                    var cabin = origin + Vector3.Up * 1.25f;
                    if (lens.IsPositionInFrustum(cabin) && Mathf.Abs(probe.Height - .45f) < .003f) framed++;
                    bool open = true;
                    for (int j = 1; j < 32; j++)
                    {
                        var point = probe.Position.Lerp(cabin, j / 32f);
                        if (point.Y <= Mathf.Max(terrain.Height(point.X, point.Z), terrain.Sea)) open = false;
                    }
                    if (open) clear++;
                }
            }
            GD.Print($"Ground camera: {attempts} angles, {framed} framed, {clear} above terrain");
            check(attempts > 0 && framed == attempts && clear == attempts,
                "Each ground stop keeps the cabin in frame above the terrain at 45 cm for all four headings");
        }
        finally
        {
            lens.Free();
        }
    }

    internal void CheckLowView(string id, Action<bool, string> check)
    {
        var body = Body(id);
        // Check the actual tyre hubs, not the higher point used to aim the camera.
        float gap = float.PositiveInfinity;
        bool inView = true;
        foreach (int end in new[] { -1, 1 })
        foreach (int side in new[] { -1, 1 })
        {
            var hub = body * new Vector3(end * VehicleModels.HalfWheelbase, .43f, side * VehicleModels.HalfTrack);
            inView &= camera.IsPositionInFrustum(hub);
            for (int i = 0; i <= 80; i++)
            {
                var p = Rig.Position.Lerp(hub, i / 80f);
                gap = Mathf.Min(gap, p.Y - Mathf.Max(terrain.Height(p.X, p.Z), terrain.Sea));
            }
        }
        GD.Print($"Low camera: {Rig.Position}, {Rig.Heading:F2} deg, minimum relief gap {gap:F3} m");
        check(gap > .06f && inView && camera.IsPositionInFrustum(body * new Vector3(0, 2.5f, 0)),
            "Roof and all wheel hubs stay in frame above the bank at 45 cm");
    }

    internal void CheckCameraLimits(FieldScenario original, Action<bool, string> check)
    {
        var probe = new Camera3D();
        scene.AddChild(probe);
        try
        {
            var test = new FieldCamera(probe);
            test.Setup(terrain, true);
            test.Shot(new(3000, 5000, 3000), Vector3.Zero, 55);
            var goal = new Vector3(0, -64 * Archipelago.Vertical, 0);
            test.Shot(test.Position, goal, 55);
            check(test.Position.DistanceTo(goal) > 5200 && probe.IsPositionInFrustum(goal),
                "Farthest diagonal stays in range on a 128 by 128 map");

            var flat = new FieldMap(12, 12, -48, [.. Enumerable.Repeat(64, 144)], [.. Enumerable.Repeat(true, 144)]);
            var plateau = new Archipelago(FieldTerrain.From(original) with { Map = flat });
            test.Setup(plateau, true);
            foreach (int x in new[] { 0, 11 })
            foreach (int z in new[] { 0, 11 })
                check(probe.IsPositionInFrustum(plateau.At(new(x, 64, z))),
                    $"Plateau corner {x},{z} fits when land lies far above the water");

            var cliff = new Archipelago(FieldTerrain.From(original) with
            {
                Map = flat with { Heights = flat.Heights.SetItem(0, -64), Land = flat.Land.SetItem(0, false) }
            });
            test.Setup(cliff, true);
            float ground = cliff.Height(7, 0, out var slope);
            var foot = new Vector3(7, ground + .45f, 0);
            test.Shot(foot, foot + Vector3.Right, 55);
            check(slope.Length() > 6 && probe.Near < .45f / Mathf.Sqrt(1 + slope.LengthSquared()) &&
                Mathf.Abs(test.Height - .45f) < .003f, "Near plane clears steep edited relief at 45 cm");
        }
        finally
        {
            probe.Free();
        }
    }

    internal int CrowdCount => grouped.Count;
    internal int CrowdPins => groups;
    internal bool Named(string id) => tags.ContainsKey(id);
    internal SurveyView? Displayed => view;

    internal void BeginAudio() => RenderAudio(Audio);
    internal bool AudioActive => Audio.IsPlaying;
    internal int Headlights => headlights.Count(l => l.Visible);
    internal float Wash(string id) => actors.TryGetValue(id, out var actor) && actor.Model.Visible ?
        actor.Effect!.GetShaderParameter("drive").AsSingle() : 0;
    internal bool HasWake(string id) => Wash(id) > .1f;
    internal float WheelGap(string id)
    {
        var actor = actors[id];
        var wheels = actor.Model.GetChild<MultiMeshInstance3D>(0).Multimesh;
        float gap = 0;
        for (int i = 0; i < 4; i++)
        {
            var point = actor.Model.Transform * (wheels.GetInstanceTransform(i).Origin - Vector3.Up * .427f);
            gap = Mathf.Max(gap, Mathf.Abs(terrain.Height(point.X, point.Z) - point.Y));
        }
        return gap;
    }
    internal void LookAtVehicle(string id, Vector3 offset, float fov)
    {
        var actor = actors[id];
        var focus = actor.Model.Position + Vector3.Up * (actor.Layer == "ground" ? 1.2f : actor.Layer == "surface" ? .88f : 0f);
        Rig.Shot(actor.Model.Position + offset, focus, fov);
        DrawScene();
    }
}
#endif
