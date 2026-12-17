using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

internal partial class OperationStage
{
    private string? subject;
    private float yaw, pitch, range, lift, clearance, minRange;
    private Vector3 velocity;
    private Vector2 pointer;
    private readonly HashSet<Key> pressed = [];
    private bool looking;
    private ulong lastInput;
    private record Glide(Transform3D Start, float Fov, float Duration);
    private Glide? glide;
    private float progress;

    public int FollowingObject { get; private set; } = -1;
    private bool Tracking => Following >= 0 || FollowingObject >= 0;
    public bool Skimming { get; private set; }
    public float Altitude => Camera.Position.Y - Surface(Camera.Position);

    private float Surface(Vector3 p) => current?.V3 == true
        ? OpLandscape.PreparedHeight(p.X, p.Z) : OpLandscape.Height(p.X, p.Z);
    private Vector3 Direction => new Vector3(Mathf.Sin(yaw), 0, -Mathf.Cos(yaw)) * Mathf.Cos(pitch) +
        Vector3.Up * Mathf.Sin(pitch);

    // Explicit film shots use the exact requested transform, independent of input easing.
    public void Look(Vector3 eye, Vector3 at)
    {
        DetachSubject();
        var dir = (at - eye).Normalized();
        if (dir == Vector3.Zero) dir = Vector3.Forward;
        Place(eye, dir);
        ReadAngles();
    }

    private void ReadAngles()
    {
        Vector3 d = -Camera.Basis.Z;
        yaw = Mathf.Atan2(d.X, -d.Z);
        pitch = Mathf.Asin(Mathf.Clamp(d.Y, -1, 1));
    }

    private void Place(Vector3 eye, Vector3 aim)
    {
        var up = Mathf.Abs(aim.Y) > .99999f ? Vector3.Forward : Vector3.Up;
        Camera.Transform = new Transform3D(Basis.LookingAt(aim, up), eye);
        Camera.Near = Mathf.Clamp((eye.Y - Surface(eye)) * .015f, .15f, 6);
        if (FollowingObject >= 0)
            Camera.Near = Math.Clamp(Math.Min(Camera.Near, .08f * range), .03f, .24f);
        dirty = true;
    }

    private void DetachSubject()
    {
        glide = null;
        velocity = default;
        Following = FollowingObject = -1;
        subject = null;
        Skimming = false;
        ReadAngles();
    }

    public void Overview()
    {
        Camera.Fov = 58;
        Look(new(2048, 4330, 3080), new(2048, 0, 2080));
    }

    public void Skim()
    {
        bool leave = Skimming;
        DetachSubject();
        if (leave) return;
        Skimming = true;
        clearance = 1.65f;
        Camera.Fov = 61;
        var eye = Camera.Position;
        eye.Y = Surface(eye) + clearance;
        pitch = 0;
        var ahead = eye + Direction * 26;
        pitch = Mathf.Atan2(Surface(ahead) + clearance - eye.Y, 26);
        Place(eye, Direction);
    }

    public void Follow(int index)
    {
        if (indices.ContainsKey(index)) Track(index, false);
        else DetachSubject();
    }

    public Vector3 ObjectPosition(int id) =>
        objects.TryGet(id, Blend, out var point, out _, out _) ? point : Vector3.Zero;

    public bool FollowObject(int objectId)
    {
        if (objectId < 0)
        {
            if (FollowingObject >= 0) DetachSubject();
            return false;
        }
        if (!objects.TryGet(objectId, Blend, out var p, out var v, out var shape)) return false;
        DetachSubject();
        FollowingObject = objectId;
        (range, minRange, pitch) = shape switch
        {
            PropShape.Missile => (6.2f, 2.2f, -.21f),
            PropShape.Rocket => (3.8f, 1.2f, -.23f),
            PropShape.Mine => (1.12f, .42f, -.62f),
            PropShape.Grenade or PropShape.Smoke or PropShape.Flare => (1.45f, .43f, -.29f),
            _ => (1.9f, .48f, -.19f)
        };
        // A short flight must be visible from its very first frame. Start on the
        // arriving subject immediately and keep a level horizon throughout its motion.
        if (v.X*v.X + v.Z*v.Z > .01f) yaw = MathF.Atan2(v.X, -v.Z) + .82f;
        // On the release frame the wing can sit between a trailing camera and the store.
        // Look in from outside the aircraft using only this spectator's visible projection.
        if (shape == PropShape.Missile && current != null)
        {
            var item = Array.Find(current.Objects, o => o.Id == objectId);
            if (item.Id == objectId && item.SpawnTick == current.Tick &&
                indices.TryGetValue(item.Actor, out int owner) &&
                Catalog.Bodies[(int)current.Units[owner].Entry.Kind].Domain == Domain.Air)
            {
                Vector3 inward = PointAt(owner) - p;
                yaw = Mathf.Atan2(inward.X, -inward.Z);
                pitch = .35f;
            }
        }
        AimAtSubject();
        marker.QueueRedraw();
        return true;
    }

    private void Track(int index, bool opening)
    {
        DetachSubject();
        int slot = indices[index];
        var unit = current!.Units[slot];
        selected = Following = index;
        subject = unit.Entry.Id;
        var (height, _) = Silhouette(unit.Entry.Kind);
        lift = height;
        (range, minRange, pitch) = unit.Entry.Kind switch
        {
            Kind.Infantry => (3.9f, 1.7f, -.13f),
            Kind.Warship or Kind.Support => (39f, 18f, -.20f),
            Kind.Boat or Kind.Sub => (14f, 6f, -.19f),
            Kind.Cargo => (34f, 16f, -.31f),
            Kind.Jet or Kind.Twin or Kind.Delta or Kind.Sweep => (21f, 9f, -.26f),
            Kind.Helicopter or Kind.Tilt => (19f, 8f, -.23f),
            _ => (12f, 5.4f, -.16f)
        };
        // Orbit angles remain relative to the horizon: the ground stays level during a bank.
        yaw = unit.State.Pose.Yaw + .68f;
        if (opening)
        {
            range = 16.8f;
            pitch = -.29f;
        }
        else
        {
            float d = PointAt(slot).DistanceTo(Camera.Position);
            glide = new(Camera.Transform, Camera.Fov, Mathf.Clamp(.24f + Mathf.Sqrt(d) * .018f, .28f, .96f));
            progress = 0;
        }
        AimAtSubject();
    }

    private void AimAtSubject()
    {
        Vector3 at;
        if (FollowingObject >= 0)
        {
            if (!objects.TryGet(FollowingObject, Blend, out at, out _, out _)) return;
        }
        else
        {
            if (!indices.TryGetValue(Following, out int slot)) return;
            at = PointAt(slot) + Vector3.Up * lift;
        }
        var eye = at - Direction * range;
        // Clear hill crests between the lens and the subject. Raise the eye rather than
        // snapping the visible model or changing its recorded height in the projection.
        int count = Mathf.Clamp(Mathf.CeilToInt(range * .4f), 6, 88);
        for (int i = 1; i <= count; i++)
        {
            float f = i / (float)count;
            var sample = at.Lerp(eye, f);
            // A ground prop sits below the camera floor. Taper the clearance at the
            // subject, otherwise a close-up of a mine would force the eye overhead.
            float floor = FollowingObject >= 0 ? .45f * f : .45f;
            float deficit = Surface(sample) + floor - sample.Y;
            if (deficit > 0) eye.Y += deficit / f;
        }
        const float framing = 46;
        if (glide is { } trip)
        {
            float t = Mathf.SmoothStep(0, trip.Duration, progress);
            var end = Basis.LookingAt((at - eye).Normalized(), Vector3.Up);
            var pos = trip.Start.Origin.Lerp(eye, t);
            pos.Y += Mathf.Min(130, trip.Start.Origin.DistanceTo(eye) * .17f) * t * (1 - t) * 4;
            pos.Y = Mathf.Max(pos.Y, Surface(pos) + .45f);
            var aim = trip.Start.Basis.Slerp(end, t);
            Place(pos, -aim.Z);
            Camera.Fov = Mathf.Lerp(trip.Fov, framing, t);
        }
        else
        {
            Place(eye, (at - eye).Normalized());
            Camera.Fov = framing;
        }
    }

    private void Fly(Vector3 axis, float dt, float scale)
    {
        if (Tracking) DetachSubject();
        dt = Mathf.Min(dt, .2f);
        int steps = Mathf.Max(1, Mathf.CeilToInt(dt * 60));
        float step = dt / steps;
        Vector3 eye = Camera.Position;
        Vector3 right = new(Mathf.Cos(yaw), 0, Mathf.Sin(yaw));
        var forward = Skimming ? Vector3.Up.Cross(right) : Direction;
        var target = (forward * axis.Z + right * axis.X + Vector3.Up * axis.Y).Normalized();
        for (int i = 0; i < steps; i++)
        {
            velocity = velocity.Lerp(target, 1 - Mathf.Exp(-19 * step));
            float speed = Mathf.Clamp(9 + (eye.Y - Surface(eye)) * .82f, 9, 240);
            var motion = velocity * (speed * scale * step);
            eye += motion;
            eye.X = Mathf.Clamp(eye.X, -450, 4546);
            eye.Z = Mathf.Clamp(eye.Z, -450, 4546);
            float floor = Surface(eye);
            if (Skimming)
            {
                clearance = Mathf.Clamp(clearance + motion.Y, .45f, 5200);
                eye.Y = floor + clearance;
            }
            eye.Y = Mathf.Clamp(eye.Y, floor + .45f, 5400);
        }
        Place(eye, Direction);
        marker.QueueRedraw();
    }

    private void Turn(Vector2 delta)
    {
        glide = null;
        float sensitivity = Camera.Fov * .000058f;
        yaw += delta.X * sensitivity;
        pitch = Mathf.Clamp(pitch - delta.Y * sensitivity, -1.546f, FollowingObject >= 0 ? 1.45f : Tracking ? .04f : 1.546f);
        if (Tracking) AimAtSubject();
        else Place(Camera.Position, Direction);
    }

    private void Zoom(float scale)
    {
        if (Tracking)
        {
            glide = null;
            range = Mathf.Clamp(range / scale, minRange, 570);
            AimAtSubject();
        }
        else
        {
            Camera.Fov = Mathf.Clamp(Camera.Fov / scale, 15, 87);
            dirty = true;
        }
    }

    private bool Active => !BlockInput && IsVisibleInTree() && GetWindow().HasFocus()
        && GetViewport().GuiGetFocusOwner() is not (LineEdit or TextEdit);

    public override void _Process(double delta)
    {
        if (current == null || !IsVisibleInTree() || BlockInput) return;
        if (glide is { } trip)
        {
            progress += (float)delta;
            if (progress >= trip.Duration) glide = null;
            dirty = true;
        }
        if (dirty && Tags) marker.QueueRedraw();
        if (!Active) { ReleaseInput(); Render(); return; }
        ulong now = Time.GetTicksUsec();
        float dt = lastInput == 0 ? 1f / 60 : (now - lastInput) * .000001f;
        lastInput = now;
        int Down(Key k) => pressed.Contains(k) || Input.IsPhysicalKeyPressed(k) ? 1 : 0;
        var axis = new Vector3(Down(Key.D) - Down(Key.A), Down(Key.E) - Down(Key.Q), Down(Key.W) - Down(Key.S));
        var sight = new Vector2(Down(Key.L) - Down(Key.J), Down(Key.K) - Down(Key.I));
        if (sight != Vector2.Zero) Turn(sight * Mathf.Min(dt, .12f) * 390);
        if (axis != Vector3.Zero)
        {
            float speed = Input.IsKeyPressed(Key.Shift) || pressed.Contains(Key.Shift) ? 5 :
                Input.IsKeyPressed(Key.Ctrl) || pressed.Contains(Key.Ctrl) ? .2f : 1;
            Fly(axis, velocity == Vector3.Zero ? Mathf.Min(dt, .095f) : dt, speed);
        }
        else velocity = default;
        Render();
        pressed.Clear();
    }

    private void ReleaseInput()
    {
        pressed.Clear();
        velocity = default;
        lastInput = 0;
        if (!looking) return;
        looking = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        if (IsInsideTree() && GetWindow().HasFocus()) GetViewport().WarpMouse(pointer);
    }

    public override void _Input(InputEvent input)
    {
        if (!Active) { ReleaseInput(); return; }
        if (input is InputEventKey { Pressed: true, Echo: false } k)
        {
            // Keep a tap lasting less than one presentation frame on a software renderer.
            if (k.PhysicalKeycode is Key.W or Key.A or Key.S or Key.D or Key.E or Key.Q or Key.I or Key.J or Key.K or Key.L)
            {
                pressed.Add(k.PhysicalKeycode);
                if (k.ShiftPressed) pressed.Add(Key.Shift);
                if (k.CtrlPressed) pressed.Add(Key.Ctrl);
            }
            else if (k.Keycode == Key.F2)
            {
                Scale3D = Scale3D > .9f ? .5f : Scale3D < .7f ? .75f : 1;
                GetViewport().SetInputAsHandled();
            }
        }
        if (!looking) return;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: false }
            or InputEventKey { Keycode: Key.Escape, Pressed: true })
        {
            ReleaseInput();
            GetViewport().SetInputAsHandled();
        }
        else if (input is InputEventMouseMotion motion)
        {
            Turn(motion.ScreenRelative);
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _GuiInput(InputEvent input)
    {
        if (BlockInput || input is not InputEventMouseButton { Pressed: true } click) return;
        switch (click.ButtonIndex)
        {
            case MouseButton.Left: Pick(click.Position); break;
            case MouseButton.WheelUp: Zoom(1.15f); break;
            case MouseButton.WheelDown: Zoom(1 / 1.15f); break;
            case MouseButton.Right:
                GetViewport().GuiReleaseFocus();
                pointer = GetViewport().GetMousePosition();
                looking = true;
                Input.MouseMode = Input.MouseModeEnum.Captured;
                break;
        }
    }
}
