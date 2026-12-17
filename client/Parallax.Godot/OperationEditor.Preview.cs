using Godot;
using Parallax.Core.Operations;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class OperationEditor
{
    private SubViewport room = null!;
    private Camera3D lens = null!;
    private Node3D? model;
    private float yaw, pitch, size, zoom;
    private Vector3 center;
    private Entry? previewed;

    private void CreatePreview(Node panel)
    {
        room = new SubViewport
        {
            Size = new(672, 372), OwnWorld3D = true, Msaa3D = Viewport.Msaa.Msaa2X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once
        };
        panel.AddChild(room);
        room.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new("203847"),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new("d9e7f8"), AmbientLightEnergy = .48f
            }
        });
        room.AddChild(new DirectionalLight3D { LightColor = new("fff3da"), LightEnergy = 1.09f, RotationDegrees = new(-48, -34, 0) });
        room.AddChild(new DirectionalLight3D { LightColor = new("c2dfff"), LightEnergy = .72f, RotationDegrees = new(-13, 111, 0) });
        lens = new Camera3D { Fov = 32, Near = .012f, Far = 450, Current = true };
        room.AddChild(lens);
        var area = Add(panel, new TextureRect
        {
            Texture = room.GetTexture(), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Stop,
            MouseDefaultCursorShape = CursorShape.Drag, TooltipText = "ドラッグで回転   /   ホイールで拡大"
        }, 16, 55, 448, 248);
        area.GuiInput += e =>
        {
            if (e is InputEventMouseMotion drag && drag.ButtonMask.HasFlag(MouseButtonMask.Left))
            {
                yaw -= drag.Relative.X * .014f;
                pitch = Mathf.Clamp(pitch + drag.Relative.Y * .012f, -.45f, 1.48f);
            }
            else if (e is InputEventMouseButton { Pressed: true } b)
                zoom = Mathf.Clamp(zoom * (b.ButtonIndex == MouseButton.WheelUp ? 1.16f :
                    b.ButtonIndex == MouseButton.WheelDown ? 1 / 1.16f : 1), .65f, 2.7f);
            Orient();
        };
    }

    private void Orient()
    {
        lens.Position = center + new Vector3(Mathf.Cos(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch),
            Mathf.Sin(yaw) * Mathf.Cos(pitch)) * (size / zoom);
        lens.LookAt(center);
        room.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    private static Aabb? Bounds(Node node)
    {
        if (node is Node3D spatial && (!spatial.Visible || spatial.Name.ToString() is "Waterline" or "Contact" or "WheelDust")) return null;
        Aabb? bounds = node is MeshInstance3D { Mesh: { } mesh } part ? part.GlobalTransform * mesh.GetAabb() : null;
        foreach (var child in node.GetChildren())
            if (Bounds(child) is { } other) bounds = bounds?.Merge(other) ?? other;
        return bounds;
    }

    private void Preview(Entry entry, Parallax.Core.Operations.Profile stats)
    {
        if (previewed == entry) return;
        if (model != null)
        {
            room.RemoveChild(model);
            model.QueueFree();
        }
        var render = new OpModel(entry, preview: true);
        model = render.Root;
        room.AddChild(model);
        render.Pose(new Unit { Hp = 100, Ammo = stats.Ammo }, 0);
        var bounds = Bounds(model) ?? new Aabb(Vector3.Zero, Vector3.One);
        center = bounds.GetCenter();
        if (entry.Kind != previewed?.Kind)
        {
            yaw = entry.Kind == Kind.Infantry ? .62f : 1.12f;
            pitch = entry.Kind == Kind.Infantry ? .08f : BodyOf(entry).Domain == Domain.Air ? .52f : .29f;
            zoom = 1;
        }
        float fit = entry.Kind switch
        {
            Kind.Four => 1.75f, Kind.Six or Kind.Eight or Kind.Sub => 1.62f, _ => 1.47f
        };
        size = Mathf.Max(.5f, Mathf.Max(bounds.Size.Y * 2.34f, Mathf.Max(bounds.Size.X, bounds.Size.Z) * fit));
        previewed = entry;
        Orient();
    }
}
