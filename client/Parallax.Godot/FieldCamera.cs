using Godot;

namespace Parallax.Client;

internal enum CameraMode { Free, Overview, Follow }

/// <summary>A metre-scale spectator rig, independent of the match clock and of the units' decisions.</summary>
internal sealed class FieldCamera(Camera3D lens)
{
    private Func<float, float, float> height = null!;
    private Archipelago? islands;
    private float roadZ, followLift, ceiling;
    private Vector3 eye;
    private float yaw, pitch;
    private float distance;
    private bool flight;
    public CameraMode Mode { get; private set; }
    public float Height => eye.Y - height(eye.X, eye.Z);
    public float Heading => Mathf.PosMod(Mathf.RadToDeg(yaw), 360);
    public float ZoomLevel => 65f / lens.Fov;

    public void Setup(Landscape landscape)
    {
        height = landscape.Height;
        roadZ = landscape.RoadZ;
        ceiling = 650;
        Configure();
        Roadside();
    }

    public void Setup(Archipelago map, bool reset)
    {
        height = map.Height;
        islands = map;
        ceiling = Mathf.Max(850, Mathf.Max(map.Depth * 1.82f, map.Width * 1.23f)) + 100;
        Configure();
        if (reset) Overview();
        else Apply();
    }

    private void Configure()
    {
        lens.Near = .085f;
        lens.Far = 5200;
        lens.Projection = Camera3D.ProjectionType.Perspective;
        lens.KeepAspect = Camera3D.KeepAspectEnum.Height;
    }

    public void Roadside()
    {
        Mode = CameraMode.Free;
        lens.Fov = 56;
        eye = new(-8.5f, 0, roadZ + 5.4f);
        eye.Y = height(eye.X, eye.Z) + 2.65f;
        LookToward(new(4.75f, height(4.75f, roadZ) + 1.4f, roadZ));
        Apply();
    }

    public void Overview()
    {
        Mode = CameraMode.Overview;
        lens.Fov = 49;
        if (islands == null)
        {
            eye = new(189, 268, roadZ + 182);
            LookToward(new(200, 0, roadZ - 5));
        }
        else
        {
            float altitude = Mathf.Max(islands.Width / 1.58f, islands.Depth) * 1.30f + 45;
            var center = new Vector3((islands.Width - Archipelago.Spacing) / 2, islands.Sea,
                (islands.Depth - Archipelago.Spacing) / 2);
            eye = center + new Vector3(0, altitude, altitude * .35f);
            LookToward(center);
        }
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
        followLift = airborne ? .2f : 1.25f;
        lens.Fov = 60;
        distance = airborne ? 16 : 9;
        yaw = airborne ? 1.26f : 1.05f;
        pitch = airborne ? -.34f : -.2f;
        Track(position);
    }

    public void Visit(Vector3 position, string layer, bool follow)
    {
        Mode = follow ? CameraMode.Follow : CameraMode.Free;
        flight = layer == "air";
        lens.Fov = 55;
        followLift = layer switch { "air" => .2f, "underwater" => 0f, "surface" => 1.45f, _ => 1.25f };
        distance = layer switch { "air" or "surface" => 16f, "underwater" => 6.4f, _ => 10.5f };
        yaw = 1.00f;
        pitch = layer switch { "air" => -.32f, "underwater" => -.035f, "surface" => -.19f, _ => -.11f };
        var anchor = position + Vector3.Up * followLift;
        // A shoreline can rise behind the camera. Prefer a clear view of the selected actor.
        for (int turn = 0; turn < 8; turn++)
        {
            var point = anchor - Direction * distance;
            if (height(point.X, point.Z) + .6f <= point.Y && (layer != "underwater" || point.Y < islands!.Sea)) break;
            yaw += Mathf.Pi / 4;
        }
        eye = anchor - Direction * distance;
        Apply();
    }

    public void Track(Vector3 position)
    {
        if (Mode != CameraMode.Follow) return;
        eye = position + Vector3.Up * followLift - Direction * distance;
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
        eye.Y = Mathf.Clamp(eye.Y, height(eye.X, eye.Z) + .45f, ceiling);
        // Retain depth precision above the archipelago without clipping the ground on descent.
        lens.Near = islands == null ? .085f : Mathf.Clamp(Height * .012f, .075f, 4);
        lens.LookAtFromPosition(eye, eye + Direction, Vector3.Up);
    }
}
