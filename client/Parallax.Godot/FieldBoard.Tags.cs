using Godot;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class FieldBoard
{
    private readonly List<Rect2> occupied = [];
    private static readonly Vector2[] Anchors = [new(21, -56), new(-116, -56), new(21, 21), new(-116, 21),
        new(41, -98), new(-154, -98), new(-136, 66), new(36, 66), new(-48, -134), new(-48, 101)];
    private static readonly Vector2 LabelSize = new(96, 30);
    public Action? Overlay { get; set; }

    internal Vector2 Project(int x, int z)
    {
        float a = x * Archipelago.Spacing, b = z * Archipelago.Spacing;
        var p = new Vector3(a, Mathf.Max(terrain.Sea, terrain.Height(a, b)), b);
        return camera.IsPositionBehind(p) ? new(-1000, -1000) : camera.UnprojectPosition(p);
    }

    public override void _Draw()
    {
        tags.Clear();
        if (terrain == null || Clean || view == null) return;
        Overlay?.Invoke();
        if (!ShowTags) return;

        bool overview = Rig.Mode == CameraMode.Overview;
        var bounds = new Rect2(Vector2.Zero, Size);
        occupied.Clear();
        foreach (var task in view.OpenTasks)
        {
            Vector2 pixel = Project(task.X, task.Z);
            if (!bounds.HasPoint(pixel)) continue;
            var accent = task.Kind == "collect" ? Mint : Gold;
            Vector2[] outline = [pixel + Vector2.Up * 8, pixel + Vector2.Right * 8, pixel + Vector2.Down * 8,
                pixel + Vector2.Left * 8, pixel + Vector2.Up * 8];
            DrawPolyline(outline, Ink, 5, true);
            DrawPolyline(outline, accent, 2.4f, true);
            if (task.Kind == "bonus") DrawCircle(pixel, 3, Gold);
        }

        foreach (var unit in view.Units.OrderByDescending(u => u.Id == selected))
        {
            var actor = actors[unit.Id];
            var p = actor.Model.Position;
            var anchor = p + Vector3.Up * (unit.Layer switch { "ground" => 2.6f, "surface" => 3.6f, _ => 1.1f });
            if (camera.IsPositionBehind(anchor)) continue;
            var pixel = camera.UnprojectPosition(anchor);
            if (!bounds.HasPoint(pixel)) continue;
            bool active = selected == unit.Id;
            Color accent = actor.Accent.Lightened(.4f);
            if (overview && unit.Layer is "air" or "underwater")
                DrawDashedLine(pixel, Project(unit.Position.X, unit.Position.Z), new Color("ffffffac"), 1.5f, 3);
            if (overview || camera.Position.DistanceTo(p) > 60)
            {
                DrawCircle(pixel, 6, Ink);
                DrawCircle(pixel, 4, accent);
                if (active) DrawArc(pixel, 11, 0, Mathf.Tau, 28, accent, 2, true);
            }
            if (!active && (Painting || view.Units.Length > 32 || occupied.Count > 18)) continue;
            foreach (var offset in Anchors)
            {
                var box = new Rect2((pixel + offset).Clamp(new Vector2(5, 6), Size - LabelSize - new Vector2(5, 6)), LabelSize);
                if (occupied.Any(other => other.Grow(4).Intersects(box))) continue;
                tags[unit.Id] = box;
                occupied.Add(box);
                DrawLine(pixel, pixel.Clamp(box.Position, box.End), accent, 1.25f, true);
                DrawStyleBox(Style(active ? accent : new Color("101712e8"), accent, 3), box);
                DrawString(Bold, box.Position + new Vector2(2, 20), $"{Short(unit.Id, 5)}  {LayerName(unit.Layer)}",
                    HorizontalAlignment.Center, 92, 14, active ? Ink : accent);
                break;
            }
        }
    }
}
