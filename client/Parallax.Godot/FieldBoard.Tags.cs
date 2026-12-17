using Godot;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class FieldBoard
{
    public bool FocusLabels { get; set; }
    private readonly List<Rect2> occupied = [];
    private static readonly Vector2[] Anchors = [new(21, -56), new(-116, -56), new(21, 21), new(-116, 21),
        new(41, -98), new(-154, -98), new(-136, 66), new(36, 66), new(-48, -134), new(-48, 101)];
    private static readonly Vector2 LabelSize = new(96, 30);


    internal Vector2 Project(int x, int z)
    {
        float a = x * Archipelago.Spacing, b = z * Archipelago.Spacing;
        var p = new Vector3(a, Mathf.Max(terrain.Sea, terrain.Height(a, b)), b);
        return camera.IsPositionBehind(p) ? new(-1000, -1000) : camera.UnprojectPosition(p);
    }

    private readonly record struct Pin(string Id, Vector2 Point, Color Tint);
    private readonly HashSet<string> grouped = [];
    private int groups;

    // Aggregate on screen after projecting the current audience. Nearby actors, the current
    // selection and small rosters retain individual pins. No lookup in the scenario roster.
    private void DrawCrowds(Rect2 bounds)
    {
        if (view == null || view.Units.Length <= 32 || Painting) return;
        var buckets = new Dictionary<Vector2I, List<Pin>>();
        var size = new Vector2(54, 44);
        foreach (var unit in view.Units)
        {
            if (unit.Id == selected) continue;
            var actor = actors[unit.Id];
            var p = actor.Model.Position;
            if (camera.IsPositionBehind(p) || camera.Position.DistanceSquaredTo(p) < 120 * 120) continue;
            var pixel = camera.UnprojectPosition(p);
            if (!bounds.HasPoint(pixel)) continue;
            var key = (Vector2I)(pixel / size);
            if (!buckets.TryGetValue(key, out var bucket)) buckets[key] = bucket = [];
            bucket.Add(new(unit.Id, pixel, actor.Accent.Lightened(.4f)));
        }
        foreach (var (key, bucket) in buckets)
        {
            if (bucket.Count < 3) continue;
            groups++;
            var centre = ((Vector2)key + Vector2.One * .5f) * size;
            var mean = Vector2.Zero;
            foreach (var pin in bucket)
            {
                grouped.Add(pin.Id);
                mean += pin.Point;
            }
            mean /= bucket.Count;
            var at = (centre + (mean - centre).Clamp(new Vector2(-5, -7), new Vector2(5, 7))).Round();
            var box = new Rect2(at - new Vector2(20, 14), new(40, 28));
            if (!bounds.Encloses(box))
            {
                // Restore individual pins at the edge instead of painting a clipped label.
                groups--;
                foreach (var pin in bucket) grouped.Remove(pin.Id);
                continue;
            }
            occupied.Add(box);
            tags[bucket.MinBy(p => p.Point.DistanceSquaredTo(mean)).Id] = box;
            DrawRect(box, new Color("101712ed"));
            DrawString(Bold, box.Position + new Vector2(0, 18), bucket.Count.ToString(),
                HorizontalAlignment.Center, box.Size.X, 15, White);
            int n = 0;
            foreach (var side in bucket.GroupBy(p => p.Tint))
            {
                float x = Mathf.Round(box.Size.X * n / bucket.Count);
                n += side.Count();
                float next = Mathf.Round(box.Size.X * n / bucket.Count);
                DrawRect(new(box.Position + new Vector2(x, 24), new Vector2(next - x, 4)), side.Key);
            }
        }
    }

    public override void _Draw()
    {
        tags.Clear();
        grouped.Clear();
        groups = 0;
        if (terrain == null || Clean || view == null) return;
        DrawEditor();
        if (!ShowTags) return;

        bool minimal = FocusLabels && !Painting && Editing == null;
        bool overview = Rig.Mode == CameraMode.Overview;
        var bounds = new Rect2(Vector2.Zero, Size);
        occupied.Clear();
        foreach (var task in minimal ? [] : view.OpenTasks)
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

        if (!minimal) DrawCrowds(bounds);
        foreach (var unit in view.Units.OrderByDescending(u => u.Id == selected))
        {
            if (grouped.Contains(unit.Id) || minimal && unit.Id != selected) continue;
            var actor = actors[unit.Id];
            var p = actor.Model.Position;
            var anchor = p + Vector3.Up * (actor.Shape switch
            {
                "infantry" => 2.07f, "tank" or "carrier" => 3.28f, "ship" => 11.9f, "jet" => 2.8f,
                "truck" => 2.6f, "boat" => 3.6f, _ => 1.1f
            });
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
                if (actor.Receipt is { } receipt && actor.Profile is { } profile)
                {
                    var start = box.Position + new Vector2(5, 26);
                    DrawLine(start, start + new Vector2(86, 0), Ink, 3);
                    if (receipt.Hp > 0)
                        DrawLine(start, start + new Vector2(86f * receipt.Hp / profile.MaxHp, 0),
                            receipt.Hp * 3 <= profile.MaxHp ? Red : active ? White : Mint, 2);
                    else DrawLine(start, start + new Vector2(86, 0), Red, 2);
                }
                break;
            }
        }
    }
}
