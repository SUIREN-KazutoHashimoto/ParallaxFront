using Godot;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class FieldBoard
{
    public (int X, int Z)? CursorCell { get; set; }
    public HashSet<(int X, int Z)> BrushPath { get; } = [];
    public string Mask { get; set; } = "";
    public FieldScenario? Editing { get; set; }
    public bool ShowGrid { get; set; } = true;

    private Vector2 Corner(int x, int z)
    {
        float a = (x - .5f) * Archipelago.Spacing, b = (z - .5f) * Archipelago.Spacing;
        Vector3 p = new(a, Mathf.Max(terrain.Sea, terrain.Height(a, b)), b);
        return camera.IsPositionBehind(p) ? new(-5000, -5000) : camera.UnprojectPosition(p);
    }

    private void DrawEditor()
    {
        if (Editing == null || map == null) return;
        var frame = new Rect2(Vector2.Zero, Size).Grow(24);
        if (Rig.Mode == CameraMode.Overview || Rig.Height > 56)
        {
            if (ShowGrid || Mask != "")
            {
                var points = new Vector2[map.Width + 1, map.Depth + 1];
                var lines = new List<Vector2>();
                for (int z = 0; z <= map.Depth; z++)
                for (int x = 0; x <= map.Width; x++)
                {
                    var p = points[x, z] = Corner(x, z);
                    if (!frame.HasPoint(p)) continue;
                    void LineTo(Vector2 next)
                    {
                        if (!frame.HasPoint(next)) return;
                        lines.Add(p);
                        lines.Add(next);
                    }
                    if (ShowGrid && x > 0) LineTo(points[x - 1, z]);
                    if (ShowGrid && z > 0) LineTo(points[x, z - 1]);
                    if (Mask == "" || x == 0 || z == 0) continue;
                    int index = (z - 1) * map.Width + x - 1;
                    bool on = Mask == "air" ? Editing.Regions.Air[index] : Editing.Regions.Ground[index] && map.Land[index];
                    var q = points[x - 1, z - 1];
                    if (!frame.HasPoint(q)) continue;
                    var color = on ? new Color("92e68155") : new Color("d6635944");
                    // Triangles keep the fill valid even where a steep cliff projects to a concave cell.
                    DrawColoredPolygon([p, points[x, z - 1], q], color);
                    DrawColoredPolygon([p, q, points[x - 1, z]], color);
                }
                if (lines.Count > 0) DrawMultiline([.. lines], new Color("18281b7c"));
            }
            foreach (var s in Editing.Slots)
            {
                var p = Project(s.Position.X, s.Position.Z);
                if (frame.HasPoint(p)) DrawRect(new(p - Vector2.One * 4, Vector2.One * 8), White, false, 1.5f);
            }
            foreach (var cell in BrushPath)
            {
                var p = Project(cell.X, cell.Z);
                if (frame.HasPoint(p)) DrawCircle(p, 4, Gold);
            }
        }
        if (CursorCell is (int cx, int cz) && FieldDomain.InBounds(map, cx, cz))
        {
            var p = Project(cx, cz);
            if (frame.HasPoint(p))
            {
                DrawArc(p, 14, 0, Mathf.Tau, 32, Ink, 5, true);
                DrawArc(p, 14, 0, Mathf.Tau, 32, White, 2, true);
                DrawLine(p - Vector2.Up * 6, p + Vector2.Up * 6, White, 1.6f);
                DrawLine(p - Vector2.Right * 6, p + Vector2.Right * 6, White, 1.6f);
            }
        }
    }
}
