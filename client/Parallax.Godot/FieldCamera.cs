using Godot;

namespace Parallax.Client;

internal enum CameraMode { Free, Overview, Follow }

/// <summary>A metre-scale spectator rig, independent of the match clock and of the units' decisions.</summary>
internal sealed class FieldCamera(Camera3D lens)
{
    private Landscape ground = null!;
    private Vector3 eye;
    private float yaw, pitch;
    private float distance;
    private bool flight;
    public CameraMode Mode { get; private set; }
    public float Height => eye.Y - ground.Height(eye.X, eye.Z);
    public float Heading => Mathf.PosMod(Mathf.RadToDeg(yaw), 360);
    public float ZoomLevel => 65f / lens.Fov;

    public void Setup(Landscape landscape)
    {
        ground = landscape;
        lens.Near = .085f;
        lens.Far = 5200;
        lens.Projection = Camera3D.ProjectionType.Perspective;
        lens.KeepAspect = Camera3D.KeepAspectEnum.Height;
        Roadside();
    }

    public void Roadside()
    {
        Mode = CameraMode.Free;
        lens.Fov = 56;
        eye = new(-8.5f, 0, ground.RoadZ + 5.4f);
        eye.Y = ground.Height(eye.X, eye.Z) + 2.65f;
        LookToward(new(4.75f, ground.Height(4.75f, ground.RoadZ) + 1.4f, ground.RoadZ));
        Apply();
    }

    public void Overview()
    {
        Mode = CameraMode.Overview;
        lens.Fov = 49;
        eye = new(189, 268, ground.RoadZ + 182);
        LookToward(new(200, 0, ground.RoadZ - 5));
        Apply();
    }

#if DEBUG
    public void Shot(Vector3 position, Vector3 focalPoint, float degrees)
    {
        Free();
        eye = position;
        lens.Fov = degrees;
        LookToward(focalPoint);
        Apply();
    }
#endif
    public void Free() => Mode = CameraMode.Free;

    public void Follow(Vector3 position, bool airborne)
    {
        Mode = CameraMode.Follow;
        flight = airborne;
        lens.Fov = 60;
        distance = airborne ? 16 : 9;
        yaw = airborne ? 1.26f : 1.05f;
        pitch = airborne ? -.34f : -.2f;
        Track(position);
    }

    public void Track(Vector3 position)
    {
        if (Mode != CameraMode.Follow) return;
        eye = position + Vector3.Up * (flight ? .2f : 1.25f) - Direction * distance;
        Apply();
    }

    private Vector3 Forward => new(Mathf.Sin(yaw), 0, -Mathf.Cos(yaw));
    private Vector3 Direction => Forward * Mathf.Cos(pitch) + Vector3.Up * Mathf.Sin(pitch);

    private void LookToward(Vector3 focus)
    {
        Vector3 dir = (focus - eye).Normalized();
        yaw = Mathf.Atan2(dir.X, -dir.Z);
        pitch = Mathf.Asin(dir.Y);
    }

    public void Look(Vector2 delta)
    {
        if (Mode == CameraMode.Overview) Free();
        float rate = .0035f / ZoomLevel;
        yaw += delta.X * rate;
        pitch = Mathf.Clamp(pitch - delta.Y * rate, -1.552f, 1.552f);
        Apply();
    }

    public void Zoom(float ratio)
    {
        if (Mode == CameraMode.Follow)
            distance = Mathf.Clamp(distance / ratio, flight ? 7f : 4.4f, 140f);
        else
            lens.Fov = Mathf.Clamp(lens.Fov / ratio, 19, 87);
        Apply();
    }

    public void Pan(Vector2 amount)
    {
        Free();
        eye += (Forward * amount.Y - Forward.Cross(Vector3.Up) * amount.X) * (.00135f * (Height + 2.5f));
        Apply();
    }

    public bool Process(double dt)
    {
        static int Down(Key key) => Input.IsPhysicalKeyPressed(key) ? 1 : 0;
        var axes = new Vector3(Down(Key.D) - Down(Key.A), Down(Key.E) - Down(Key.Q), Down(Key.W) - Down(Key.S));
        var sight = new Vector2(Down(Key.L) - Down(Key.J), Down(Key.K) - Down(Key.I));
        if (sight != Vector2.Zero)
            Look(sight * (float)Math.Min(dt, .12) * (Input.IsKeyPressed(Key.Ctrl) ? 95 : 435));
        if (axes == Vector3.Zero) return sight != Vector2.Zero;
        Move(axes, dt, Input.IsKeyPressed(Key.Shift), Input.IsKeyPressed(Key.Ctrl));
        return true;
    }

    public void Move(Vector3 axes, double dt, bool fast, bool slow)
    {
        Free();
        float speed = (slow ? .18f : fast ? 4.5f : 1) * Mathf.Clamp(8 + Height * .68f, 8, 138);
        var offset = (Forward.Cross(Vector3.Up) * axes.X + Vector3.Up * axes.Y + Direction * axes.Z).Normalized();
        eye += offset * speed * (float)Math.Min(dt, .12);
        Apply();
    }

    private void Apply()
    {
        eye.X = Mathf.Clamp(eye.X, -260, 660);
        eye.Z = Mathf.Clamp(eye.Z, ground.RoadZ - 370, ground.RoadZ + 370);
        eye.Y = Mathf.Clamp(eye.Y, ground.Height(eye.X, eye.Z) + .45f, 650);
        lens.LookAtFromPosition(eye, eye + Direction, Vector3.Up);
    }
}
