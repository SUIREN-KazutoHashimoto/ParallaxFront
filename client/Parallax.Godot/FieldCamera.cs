using Godot;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Parallax.Client;

internal enum CameraMode { Free, Overview, Follow, Surface, Guided }

/// <summary>A metre-scale spectator rig, independent of the match clock and of the units' decisions.</summary>
internal sealed class FieldCamera(Camera3D lens)
{
    private Func<float, float, float> height = null!;
    private Archipelago? islands;
    private float roadZ, followLift, ceiling;
    private Vector3 eye;
    private float yaw, pitch;
    private float distance, clearance;
    private Vector3 inputVelocity;
    internal readonly record struct Controls(Vector3 Axes, Vector2 Sight, bool Fast = false, bool Slow = false);
    private Controls previousControls;
    private long? previousFrame;
    private bool previousFrameStalled;
    private readonly record struct View(Vector3 Position, float Yaw, float Pitch, float Fov, float? SurfaceHeight);
    private sealed record Glide(View From, View To, float Duration, float Ratio, bool OverWater, CameraMode EndMode)
    {
        internal float Elapsed;
    }
    private readonly Dictionary<int, View> views = [];
    private Glide? path;
    internal bool Gliding => path != null;
    private bool flight;
    public CameraMode Mode { get; private set; }
    public float Height => eye.Y - (islands != null && eye.Y < islands.Sea
        ? height(eye.X, eye.Z) : SurfaceAtEye);
    private float SurfaceAtEye => Math.Max(height(eye.X, eye.Z), islands?.Sea ?? float.MinValue);
    internal Vector3 Position => eye;
    public string Clearance => Height.ToString(Height < 10 ? "0.00" : "0.0",
        System.Globalization.CultureInfo.InvariantCulture);
    public float Heading => Mathf.PosMod(Mathf.RadToDeg(yaw), 360);
    public float ZoomLevel => 65f / lens.Fov;

    public void Setup(Landscape landscape)
    {
        views.Clear();
        height = landscape.Height;
        roadZ = landscape.RoadZ;
        ceiling = 650;
        Configure();
        Roadside();
    }

    public void Setup(Archipelago map, bool reset)
    {
        path = null;
        height = map.Height;
        islands = map;
        ceiling = Mathf.Max(850, Mathf.Max(map.Depth * 1.82f, map.Width * 1.23f)) + 100;
        Configure();
        if (reset) { views.Clear(); Overview(); }
        else Apply();
    }

    private void Configure()
    {
        lens.Near = .085f;
        // The opposite corner of the largest chart must be visible from the flight limit.
        lens.Far = islands == null ? 5200 : 5600;
        lens.Projection = Camera3D.ProjectionType.Perspective;
        lens.KeepAspect = Camera3D.KeepAspectEnum.Height;
    }

    public void Roadside()
    {
        Free();
        lens.Fov = 56;
        eye = new(-8.5f, 0, roadZ + 5.4f);
        eye.Y = height(eye.X, eye.Z) + 2.65f;
        LookToward(new(4.75f, height(4.75f, roadZ) + 1.4f, roadZ));
        Apply();
    }

    public void Overview()
    {
        path = null;
        inputVelocity = default;
        Mode = CameraMode.Overview;
        lens.Fov = 49;
        if (islands == null)
        {
            eye = new(189, 268, roadZ + 182);
            LookToward(new(200, 0, roadZ - 5));
        }
        else
        {
            // Fit the near two corners of the public terrain envelope, accounting for pitch,
            // edited relief and the current viewport. No actor data enters this calculation.
            const float tilt = .35f;
            const float norm2 = 1 + tilt * tilt;
            var size = lens.GetViewport().GetVisibleRect().Size;
            float aspect = Mathf.Max(1, size.X) / Mathf.Max(1, size.Y);
            float halfDepth = islands.Depth * .5f;
            float extent = 1.06f * Mathf.Max(halfDepth, islands.Width * .5f * Mathf.Sqrt(norm2) / aspect);
            float rise = (extent / Mathf.Tan(Mathf.DegToRad(lens.Fov * .5f)) + tilt * halfDepth) / norm2;
            float available = Mathf.Min(ceiling - islands.Top, (halfDepth + 680) / tilt);
            float normal = Mathf.Max(islands.Width / 1.58f, islands.Depth) * 1.30f + 45;
            float altitude = Mathf.Min(available, Mathf.Max(rise, normal));
            if (rise > available)
                lens.Fov = Mathf.Min(130, 2 * Mathf.RadToDeg(Mathf.Atan2(extent, altitude * norm2 - tilt * halfDepth)));
            var center = new Vector3((islands.Width - Archipelago.Spacing) / 2, islands.Top,
                (islands.Depth - Archipelago.Spacing) / 2);
            eye = center + new Vector3(0, altitude, altitude * tilt);
            LookToward(center);
        }
        Apply();
    }

    public void Shot(Vector3 position, Vector3 focalPoint, float degrees)
    {
        Free();
        Mode = CameraMode.Guided;
        eye = position;
        lens.Fov = degrees;
        LookToward(focalPoint);
        Apply();
    }

    public void Free()
    {
        path = null;
        if (Mode == CameraMode.Follow) LookToward(eye - lens.Basis.Z);
        inputVelocity = default;
        Mode = CameraMode.Free;
    }

    public void Skim()
    {
        path = null;
        if (Mode == CameraMode.Surface) { Free(); return; }
        inputVelocity = default;
        Mode = CameraMode.Surface;
        clearance = 1.65f;
        // Only set pitch on entry. A horizontal gaze on a steep bank would fill the lens with soil.
        float slope = -.028f;
        foreach (float ahead in new float[] { 2.1f, 4.8f, 9, 16 })
        {
            var point = eye + Forward * ahead;
            float ground = Math.Max(height(point.X, point.Z), islands?.Sea ?? float.MinValue);
            slope = Mathf.Max(slope, Mathf.Atan2(ground - SurfaceAtEye - .17f, ahead));
        }
        pitch = Mathf.Min(slope, 1.20f);
        lens.Fov = 60;
        Apply();
    }

    private View Capture()
    {
        var dir = -lens.Basis.Z;
        return new(eye, Mathf.Atan2(dir.X, -dir.Z), Mathf.Asin(Mathf.Clamp(dir.Y, -1, 1)), lens.Fov,
            Mode == CameraMode.Surface ? Height : null);
    }

    private void Place(View view, CameraMode mode)
    {
        Mode = mode;
        (eye, yaw, pitch, lens.Fov, _) = view;
        if (view.SurfaceHeight is float h) clearance = Mathf.Max(.45f, h);
        Apply();
    }

    public void Transition(Action destination)
    {
        var here = Capture();
        destination();
        if (Mode is CameraMode.Free or CameraMode.Overview or CameraMode.Surface) FlyBetween(here, Capture(), Mode);
    }

    private void FlyBetween(View here, View saved, CameraMode endMode)
    {
        Free();
        SuspendInput();
        (eye, yaw, pitch, lens.Fov, _) = here;
        float sea = islands?.Sea ?? float.MinValue;
        bool above = eye.Y >= sea && saved.Position.Y >= sea;
        float Room(Vector3 p) => 12 + Mathf.Max(0, p.Y - Mathf.Max(height(p.X, p.Z), above ? sea : float.MinValue));
        float ratio = Mathf.Clamp(Room(saved.Position) / Room(eye), .028f, 36);
        float duration = Mathf.Clamp(1.04f + .23f * Mathf.Sqrt(eye.DistanceTo(saved.Position)), 1.25f, 9);
        path = new(here, saved, duration, ratio, above, endMode);
        Apply();
    }

    // Viewpoints live only on this board. Recalling one never moves a piece, locks to its identity,
    // changes who is observing, or advances the clock.
    public string Viewpoint(int number, bool store, bool glide = false)
    {
        var here = Capture();
        if (store)
        {
            views[number] = here;
            return $"視点 {number} を保存しました";
        }
        if (!views.TryGetValue(number, out var saved)) return $"Ctrl + {number} で現在の視点を保存できます";
        var mode = saved.SurfaceHeight.HasValue ? CameraMode.Surface : CameraMode.Free;
        if (glide) FlyBetween(here, saved, mode);
        else
        {
            Free();
            Place(saved, mode);
        }
        return "";
    }

    // Cover more metres per second at altitude, with a flat tangent at both ends. The clock
    // driving this move is the viewport's, so it also works when a match or replay is paused.
    internal bool AdvanceView(double delta)
    {
        if (path is not { } trip) return false;
        trip.Elapsed += (float)delta;
        if (trip.Elapsed >= trip.Duration)
        {
            path = null;
            Place(trip.To, trip.EndMode);
            return true;
        }
        float t = Mathf.SmoothStep(0, trip.Duration, trip.Elapsed);
        float distance = Mathf.Abs(trip.Ratio - 1) < .015f ? t :
            (Mathf.Pow(trip.Ratio, t) - 1) / (trip.Ratio - 1);
        eye = trip.From.Position.Lerp(trip.To.Position, distance);
        if (trip.OverWater && islands != null) eye.Y = Mathf.Max(eye.Y, islands.Sea);
        yaw = Mathf.LerpAngle(trip.From.Yaw, trip.To.Yaw, t);
        pitch = Mathf.Lerp(trip.From.Pitch, trip.To.Pitch, t);
        lens.Fov = Mathf.Lerp(trip.From.Fov, trip.To.Fov, t);
        Apply();
        return true;
    }

    public void Follow(Vector3 position, bool airborne)
    {
        path = null;
        inputVelocity = default;
        Mode = CameraMode.Follow;
        flight = airborne;
        followLift = airborne ? .2f : 1.25f;
        lens.Fov = 60;
        distance = airborne ? 16 : 9;
        yaw = airborne ? 1.26f : 1.05f;
        pitch = airborne ? -.34f : -.2f;
        Track(position);
    }

    public void Visit(Transform3D body, string layer, bool follow, string? shape = null)
    {
        path = null;
        inputVelocity = default;
        Mode = follow ? CameraMode.Follow : CameraMode.Free;
        flight = layer == "air";
        lens.Fov = 55;
        followLift = layer switch { "air" => .2f, "underwater" => 0f, "surface" => 1.45f, _ => 1.25f };
        distance = layer switch { "air" or "surface" => 16f, "underwater" => 6.4f, _ => 10.5f };
        yaw = 1.00f;
        pitch = layer switch { "air" => -.32f, "underwater" => -.035f, "surface" => -.19f, _ => -.11f };
        if (shape is "infantry" or "tank" or "carrier" or "jet" or "ship")
        {
            var (lift, offset, fov) = shape switch
            {
                "infantry" => (.92f, new Vector3(2.56f, 1.38f, 2.32f), 42f),
                "tank" => (1.45f, new Vector3(7.5f, 2.85f, 9.1f), 40f),
                "carrier" => (1.39f, new Vector3(6.5f, 2.6f, 8.7f), 40f),
                "jet" => (.54f, new Vector3(9.4f, 5.3f, 13.6f), 42f),
                _ => (3.95f, new Vector3(19, 8.6f, 27), 42f)
            };
            followLift = lift;
            lens.Fov = fov;
            Vector3 front = (body.Basis.X with { Y = 0 }).Normalized();
            Vector3 horizontal = front * offset.X + front.Cross(Vector3.Up) * offset.Z;
            yaw = Mathf.Atan2(-horizontal.X, horizontal.Z);
            distance = (offset - Vector3.Up * lift).Length();
            pitch = Mathf.Asin((lift - offset.Y) / distance);
            Frame(body.Origin + Vector3.Up * lift);
            return;
        }
        var anchor = body.Origin + Vector3.Up * followLift;
        if (layer == "ground")
        {
            var offset = GroundCameraOffset(body);
            yaw = Mathf.Atan2(-offset.X, offset.Z);
            if (!follow)
            {
                distance = (offset - Vector3.Up * followLift).Length();
                pitch = Mathf.Asin((followLift - offset.Y) / distance);
            }
            Frame(anchor);
            return;
        }
        // A shoreline can rise behind the camera. Prefer a clear view of the selected actor.
        for (int turn = 0; turn < 8; turn++)
        {
            var point = anchor - Direction * distance;
            if (height(point.X, point.Z) + .6f <= point.Y && (layer != "underwater" || point.Y < islands!.Sea)) break;
            yaw += Mathf.Pi / 4;
        }
        Frame(anchor);
    }

    // Choose the initial angle only. Skimming, dragging and recalling a saved camera
    // never search for a new angle or read the positions of other actors.
    private Vector3 GroundCameraOffset(Transform3D body)
    {
        var front = body.Basis.X with { Y = 0 };
        front = front.Normalized();
        var center = body.Origin;
        float best = float.PositiveInfinity;
        Vector3 result = default;
        // Keep the camera near the open lanes. Most trees and buildings occupy the lots
        // between them. Check the relief all the way down to a tyre-height composition.
        const float spacing = Archipelago.Spacing;
        static float ToLane(float x) => Mathf.Abs(x - Mathf.Round(x / spacing) * spacing);
        for (int n = 0; n < 32; n++)
        {
            var direction = front.Rotated(Vector3.Up, n * Mathf.Tau / 32);
            for (int ring = 0; ring < 2; ring++)
            {
                var offset = direction * (ring == 0 ? 8.35f : 6.65f);
                var point = center + offset;
                float bed = islands!.Height(point.X, point.Z, out var slope);
                float rise = Mathf.Max(bed, islands.Sea) - center.Y;
                float cost = 1.3f * Mathf.Abs(rise) + slope.Length() + .24f * ring +
                    2.5f * Mathf.Abs(.79f - front.Dot(direction)) + (bed < islands.Sea ? 2 : 0);
                if (cost >= best) continue;
                float bump = 0, lane = 0;
                for (int i = 1; i <= 16; i++)
                {
                    float t = i / 16f;
                    var p = center + offset * t;
                    float floor = Mathf.Max(height(p.X, p.Z), islands.Sea);
                    bump = Mathf.Max(bump, floor - (center.Y + t * rise));
                    lane = Mathf.Max(lane, Mathf.Min(ToLane(p.X), ToLane(p.Z)));
                }
                cost += 18 * Mathf.Max(0, bump - .08f) + .85f * Mathf.Max(0, lane - 1.8f);
                if (cost >= best) continue;
                best = cost;
                result = offset + Vector3.Up * (rise + 1.9f);
            }
        }
        return result;
    }

    public void Track(Vector3 position)
    {
        if (Mode != CameraMode.Follow) return;
        Frame(position + Vector3.Up * followLift);
    }

    private void Frame(Vector3 anchor)
    {
        // Keep the selected piece centred when a slope reaches between it and the orbiting camera.
        eye = anchor - Direction * distance;
        int count = Mathf.Clamp(Mathf.CeilToInt(distance / 1.25f), 6, 72);
        for (int i = 1; i <= count; i++)
        {
            float t = i / (float)count;
            var p = anchor.Lerp(eye, t);
            float gap = height(p.X, p.Z) + .45f - p.Y;
            if (gap > 0) eye.Y += gap / t;
        }
        if (islands != null) eye = CoastSettlements.FrameAboveRoofs(islands, anchor, eye);
        Apply();
        lens.LookAt(anchor, Vector3.Up);
        if (Mode == CameraMode.Free) LookToward(anchor);
    }

    private Vector3 Forward => new(Mathf.Sin(yaw), 0, -Mathf.Cos(yaw));
    private Vector3 Direction => Forward * Mathf.Cos(pitch) + Vector3.Up * Mathf.Sin(pitch);

    private void LookToward(Vector3 focus)
    {
        Vector3 dir = (focus - eye).Normalized();
        yaw = Mathf.Atan2(dir.X, -dir.Z);
        pitch = Mathf.Asin(Mathf.Clamp(dir.Y, -1, 1));
    }

    public void Look(Vector2 delta)
    {
        path = null;
        if (Mode is CameraMode.Overview or CameraMode.Guided) Free();
        float rate = .0035f / ZoomLevel;
        yaw += delta.X * rate;
        pitch = Mathf.Clamp(pitch - delta.Y * rate, -1.552f, 1.552f);
        Apply();
    }

    public void Zoom(float ratio)
    {
        if (Mode == CameraMode.Guided) Free();
        path = null;
        if (Mode == CameraMode.Follow)
            distance = Mathf.Clamp(distance / ratio, flight ? 7f : 4.4f, 140f);
        else
            lens.Fov = Mathf.Clamp(lens.Fov / ratio, 19, 87);
        Apply();
    }

    public void Pan(Vector2 amount)
    {
        path = null;
        if (Mode != CameraMode.Surface) Free();
        eye += (Forward * amount.Y - Forward.Cross(Vector3.Up) * amount.X) * (.00135f * (Height + 2.5f));
        Apply();
    }

    // Discard the interval outside the active viewport. Keep a pending glide at its current pose.
    internal void SuspendInput()
    {
        previousFrame = null;
        previousFrameStalled = false;
        previousControls = default;
        inputVelocity = default;
    }

    // Godot caps the engine delta on slow displays. Use monotonic time only for interactive
    // navigation. Offline rendering drives Shot or AdvanceView directly from its own timeline.
    internal bool Process(long now, Controls controls)
    {
        double elapsed = previousFrame is long before ? Stopwatch.GetElapsedTime(before, now).TotalSeconds : 0;
        bool stalled = elapsed > 1.5;
        // Ignore a single stall. If the display stays this slow, allow up to one second
        // per frame to keep the controls usable without carrying a backlog forward.
        if (stalled && previousFrameStalled) elapsed = 1;
        else if (stalled || elapsed < 0)
        {
            SuspendInput();
            elapsed = 0;
        }
        previousFrameStalled = stalled;
        previousFrame = now;
        var (axes, sight, fast, slow) = controls;
        bool changed = controls != previousControls;
        previousControls = controls;
        if (axes == Vector3.Zero) inputVelocity = default;
        if (axes == Vector3.Zero && sight == Vector2.Zero) return AdvanceView(elapsed);

        // Avoid charging an entire slow frame to a newly pressed key. For a continued hold,
        // sample acceleration, clearance and altitude-dependent speed in small increments.
        if (changed) elapsed = Math.Min(elapsed, .12);
        int steps = Math.Max(1, (int)Math.Ceiling(elapsed * 60));
        double dt = elapsed / steps;
        var target = axes.Normalized();
        if (target.Dot(inputVelocity) < 0) inputVelocity = default;
        float ease = 1f - Mathf.Exp(-18f * (float)dt);
        for (int i = 0; i < steps; i++)
        {
            if (sight != Vector2.Zero) Look(sight * (float)dt * (slow ? 95 : 435));
            if (axes == Vector3.Zero) continue;
            inputVelocity = inputVelocity.Lerp(target, ease);
            Move(inputVelocity, dt, fast, slow);
        }
        return true;
    }

    public void Move(Vector3 axes, double dt, bool fast, bool slow)
    {
        path = null;
        bool skim = Mode == CameraMode.Surface;
        if (!skim)
        {
            if (Mode == CameraMode.Follow) LookToward(eye - lens.Basis.Z);
            Mode = CameraMode.Free;
        }
        float speed = (slow ? .18f : fast ? 4.5f : 1) * Mathf.Clamp(8 + Height * .68f, 8, 138);
        var offset = (Forward.Cross(Vector3.Up) * axes.X + Vector3.Up * axes.Y + (skim ? Forward : Direction) * axes.Z)
            .Normalized() * Math.Min(1, axes.Length()) * speed * (float)Math.Min(dt, .12);
        if (skim) clearance = Mathf.Clamp(clearance + offset.Y, .45f, Mathf.Max(.45f, ceiling - SurfaceAtEye));
        eye += offset;
        Apply();
    }

    private void Apply()
    {
        if (islands == null)
        {
            eye.X = Mathf.Clamp(eye.X, -260, 660);
            eye.Z = Mathf.Clamp(eye.Z, roadZ - 370, roadZ + 370);
        }
        else
        {
            eye.X = Mathf.Clamp(eye.X, -420, islands.Width + 420);
            eye.Z = Mathf.Clamp(eye.Z, -420, islands.Depth + 690);
        }
        if (Mode == CameraMode.Surface) eye.Y = SurfaceAtEye + clearance;
        Vector2 slope = default;
        float ground = islands == null ? height(eye.X, eye.Z) : islands.Height(eye.X, eye.Z, out slope);
        eye.Y = Mathf.Clamp(eye.Y, ground + .45f, ceiling);
        // The near plane must fit the perpendicular clearance on a steep, hand-painted slope.
        // At the waterline the visible surface can be much closer than the seabed.
        if (islands != null)
        {
            float room = (eye.Y - ground) / Mathf.Sqrt(1 + slope.LengthSquared());
            if (ground < islands.Sea) room = Mathf.Min(room, Mathf.Abs(eye.Y - islands.Sea));
            float near = Mathf.Clamp(Height * .012f, .075f, 4);
            lens.Near = Mathf.Max(.004f, Mathf.Min(near, .44f * room));
        }
        // Set the basis directly. Adding a one-metre direction to a distant position loses angular precision.
        lens.Transform = new Transform3D(Basis.LookingAt(Direction, Vector3.Up), eye);
    }
}
