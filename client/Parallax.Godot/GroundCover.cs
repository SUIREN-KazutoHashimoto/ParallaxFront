using Godot;
using static Godot.GeometryInstance3D;

namespace Parallax.Client;

/// <summary>Small bent grasses and seed heads, streamed around a low camera on a fixed world grid.
/// The mesh, seed and sample locations never depend on the direction from which a tile is reached.</summary>
internal sealed class GroundCover
{
    private const int Step = 8, Count = 222, Radius = 2;
    private readonly Node3D host;
    private readonly Func<float, float, float> height;
    private readonly Func<float, float, float, bool> open;
    private readonly int seed;
    private readonly Mesh bunch;
    private readonly ShaderMaterial finish;
    private readonly Dictionary<Vector2I, MultiMeshInstance3D> patches = [];
    private readonly Stack<MultiMeshInstance3D> idle = new();
    private Vector2I? last;

    public GroundCover(Node3D parent, Func<float, float, float> elevation,
        Func<float, float, float, bool> allow, int variation)
    {
        height = elevation;
        open = allow;
        seed = variation;
        host = new Node3D { Name = "GroundCover" };
        parent.AddChild(host);
        finish = new ShaderMaterial { Shader = GD.Load<Shader>("res://Sward.gdshader") };
        finish.SetShaderParameter("fine", true);
        bunch = Tuft(finish);
    }

    public void Update(Vector3 eye, double time, bool light)
    {
        bool low = !light && eye.Y - height(eye.X, eye.Z) < 19;
        host.Visible = low;
        if (!low) return;
        finish.SetShaderParameter("display_time", (float)time);
        var anchor = new Vector2I(Mathf.FloorToInt(eye.X / Step), Mathf.FloorToInt(eye.Z / Step));
        if (anchor == last) return;
        last = anchor;
        foreach (var p in patches.Keys.ToArray())
        {
            if (Math.Abs(p.X - anchor.X) <= Radius && Math.Abs(p.Y - anchor.Y) <= Radius) continue;
            idle.Push(patches[p]);
            patches.Remove(p);
        }
        for (int i = -Radius; i <= Radius; i++)
        for (int j = -Radius; j <= Radius; j++)
        {
            var tile = anchor + new Vector2I(i, j);
            if (patches.ContainsKey(tile)) continue;
            if (!idle.TryPop(out var patch))
            {
                patch = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh
                    {
                        TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true,
                        Mesh = bunch, InstanceCount = Count
                    },
                    CastShadow = ShadowCastingSetting.Off
                };
                host.AddChild(patch);
            }
            Populate(patch.Multimesh, tile);
            patches.Add(tile, patch);
        }
    }

    private void Populate(MultiMesh batch, Vector2I tile)
    {
        var random = new Random(unchecked(seed ^ tile.X * 73856093 ^ tile.Y * 19349663));
        int n = 0;
        for (int i = 0; i < Count; i++)
        {
            float x = (tile.X + random.NextSingle()) * Step, z = (tile.Y + random.NextSingle()) * Step;
            float y = height(x, z);
            if (!open(x, z, y)) continue;
            float dx = (height(x + .14f, z) - height(x - .14f, z)) / .28f;
            float dz = (height(x, z + .14f) - height(x, z - .14f)) / .28f;
            if (dx * dx + dz * dz > .49f) continue;
            float sunlight = .49f + .28f * Mathf.Sin(x * .39f + z * .16f)
                + .14f * Mathf.Cos(z * .83f - x * .29f) + .17f * (random.NextSingle() - .5f);
            float length = (.55f + .56f * random.NextSingle()) * (.56f + .78f * sunlight);
            float scale = .68f + .58f * random.NextSingle();
            var slope = new Basis(new Vector3(1, dx, 0), Vector3.Up, new Vector3(0, dz, 1));
            var rotation = new Basis(Vector3.Up, random.NextSingle() * Mathf.Tau);
            var basis = slope * rotation.ScaledLocal(new(scale, length, scale));
            var tint = new Color("718644").Lerp(new("ceb375"), sunlight);
            batch.SetInstanceTransform(n, new(basis, new Vector3(x, y - .019f, z)));
            batch.SetInstanceColor(n++, tint);
        }
        batch.VisibleInstanceCount = n;
    }

    private static Mesh Tuft(Material finish)
    {
        var random = new Random(819);
        List<Vector3> vertices = [], normals = [];
        List<Color> colors = [];
        List<int> indices = [];
        void Point(Vector3 p, Color color)
        {
            vertices.Add(p);
            normals.Add(Vector3.Up);
            colors.Add(color);
        }
        for (int i = 0; i < 15; i++)
        {
            var turn = new Basis(Vector3.Up, Mathf.Tau * random.NextSingle());
            var radial = turn.X;
            var root = radial * (.03f + random.NextSingle() * .29f);
            float width = .0029f + .0057f * random.NextSingle();
            var blade = turn.Z * width;
            var bend = radial * (.025f + random.NextSingle() * .143f);
            var stalk = Vector3.Up * (.09f + .18f * random.NextSingle() + (i < 2 ? .11f : 0));
            var middle = root + bend * .28f + stalk * .57f;
            var tip = root + bend + stalk;
            int a = vertices.Count;
            Point(root - blade, new("978e6a"));
            Point(root + blade, new("88845b"));
            Point(middle - blade * .63f, new("bea975"));
            Point(middle + blade * .63f, new("cac487"));
            Point(tip, Colors.White);
            indices.AddRange([a, a + 1, a + 2, a + 2, a + 1, a + 3, a + 2, a + 3, a + 4]);
            if (i >= 2) continue;
            var awn = stalk * .17f + bend * .18f;
            var ear = tip + awn * .36f;
            Point(tip - awn * .13f, new("c5ac6a"));
            Point(ear - blade * .68f, new("e6c68a"));
            Point(ear + blade * .68f, new("f3db9f"));
            Point(tip + awn, new("ffedb7"));
            indices.AddRange([a + 5, a + 6, a + 7, a + 6, a + 7, a + 8]);
        }
        var mesh = MeshFactory.Make([.. vertices], [.. normals], [.. indices], [.. colors]);
        mesh.SurfaceSetMaterial(0, finish);
        return mesh;
    }
}
