using Godot;
using GMesh = Godot.Mesh;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    // All paint colours share a single lit surface. Only glazing and the instanced wheels need other materials.
    private sealed class Parts
    {
        private readonly List<Vector3> points = [];
        private readonly List<Vector3> normals = [];
        private readonly List<Color> colors = [];

        private void Face(Color color, Vector3 a, Vector3 b, Vector3 c, Vector3 outward,
            Vector3 na = default, Vector3 nb = default, Vector3 nc = default)
        {
            var n = (c - a).Cross(b - a);
            if (n.LengthSquared() < 1e-14f) return;
            if (n.Dot(outward) < 0)
            {
                (b, c) = (c, b);
                (nb, nc) = (nc, nb);
                n = -n;
            }
            if (na == Vector3.Zero) na = nb = nc = n.Normalized();
            points.Add(a); points.Add(b); points.Add(c);
            normals.Add(na); normals.Add(nb); normals.Add(nc);
            colors.Add(color); colors.Add(color); colors.Add(color);
        }

        public void Quad(Color color, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
        {
            Face(color, a, b, c, outward);
            Face(color, a, c, d, outward);
        }

        public void Box(Color color, Vector3 center, Vector3 size, Basis? basis = null)
        {
            var axes = basis ?? Basis.Identity;
            var x = axes.X * size.X / 2;
            var y = axes.Y * size.Y / 2;
            var z = axes.Z * size.Z / 2;
            void Wall(Vector3 d, Vector3 u, Vector3 v) =>
                Quad(color, center + d - u - v, center + d + u - v, center + d + u + v, center + d - u + v, d);
            Wall(x, y, z); Wall(-x, y, z);
            Wall(y, z, x); Wall(-y, z, x);
            Wall(z, x, y); Wall(-z, x, y);
        }

        public void Panel(Color color, float centerZ, float thickness, Vector2[] profile)
        {
            Vector3[] Ring(float z) => profile.Select(p => new Vector3(p.X, p.Y, z)).ToArray();
            Loft([Ring(centerZ - thickness / 2), Ring(centerZ + thickness / 2)], (_, _) => color, false);
        }

        public void Rod(Color color, Vector3 from, Vector3 to, float radius, int sides = 10)
        {
            var axis = (to - from).Normalized();
            var u = axis.Cross(Mathf.Abs(axis.Y) < .9f ? Vector3.Up : Vector3.Right).Normalized();
            var v = axis.Cross(u);
            var ring = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float angle = i * Mathf.Tau / sides;
                ring[i] = (Mathf.Cos(angle) * u + Mathf.Sin(angle) * v) * radius;
            }
            Loft([ring.Select(p => p + from).ToArray(), ring.Select(p => p + to).ToArray()], (_, _) => color);
        }

        // Join matching contours. Smooth normals follow both the contour and the sweep of the body or wing.
        public void Loft(Vector3[][] rings, Func<int, int, Color> tint, bool smooth = true)
        {
            int n = rings[0].Length;
            var centers = rings.Select(r => r.Aggregate(Vector3.Zero, (a, b) => a + b) / n).ToArray();
            var ns = new Vector3[rings.Length, n];
            for (int r = 0; r < rings.Length && smooth; r++)
            {
                for (int i = 0; i < n; i++)
                {
                    var around = rings[r][(i + 1) % n] - rings[r][(i + n - 1) % n];
                    var along = rings[Math.Min(r + 1, rings.Length - 1)][i] - rings[Math.Max(r - 1, 0)][i];
                    var normal = around.Cross(along).Normalized();
                    ns[r, i] = normal.Dot(rings[r][i] - centers[r]) < 0 ? -normal : normal;
                }
            }
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Face(tint(0, i), centers[0], rings[0][i], rings[0][j], centers[0] - centers[1]);
                Face(tint(rings.Length - 2, i), centers[^1], rings[^1][i], rings[^1][j], centers[^1] - centers[^2]);
                for (int r = 0; r < rings.Length - 1; r++)
                {
                    var a = rings[r][i]; var b = rings[r][j];
                    var c = rings[r + 1][j]; var d = rings[r + 1][i];
                    var outward = (a + b) / 2 - centers[r];
                    var color = tint(r, i);
                    Face(color, a, b, c, outward, ns[r, i], ns[r, j], ns[r + 1, j]);
                    Face(color, a, c, d, outward, ns[r, i], ns[r + 1, j], ns[r + 1, i]);
                }
            }
        }

        public ArrayMesh Mesh()
        {
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)GMesh.ArrayType.Max);
            arrays[(int)GMesh.ArrayType.Vertex] = points.ToArray();
            arrays[(int)GMesh.ArrayType.Normal] = normals.ToArray();
            arrays[(int)GMesh.ArrayType.Color] = colors.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(GMesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }
}
