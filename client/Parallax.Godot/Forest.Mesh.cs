using Godot;

namespace Parallax.Client;

internal static partial class Forest
{
    private sealed class PlantMesh
    {
        private readonly List<Vector3> points = [], normals = [];
        private readonly List<Vector2> uv = [];
        private readonly List<Color> colors = [];
        private readonly List<int> indices = [];
        private readonly Random random = new(8367);
        private static readonly Vector3 Up = Vector3.Up;
        private static readonly Vector2 Wood = new(.5f, .95f);
        private static readonly Color Bark = new("766149");
        private const float Spiral = 2.399963f; // Golden angle between successive branches.

        private float R(float min, float max) => Mathf.Lerp(min, max, random.NextSingle());
        private static Vector3 Radial(float angle) => new(Mathf.Cos(angle), 0, Mathf.Sin(angle));

        public ArrayMesh Build(Kind species, bool detail, Material material)
        {
            if (species == Kind.Pine) Pine(detail);
            else Broadleaf(detail, species == Kind.Shrub);
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = points.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(0, material);
            return mesh;
        }

        private void Vertex(Vector3 point, Vector3 normal, Vector2 coord, Color color)
        {
            points.Add(point);
            normals.Add(normal.Normalized());
            uv.Add(coord);
            colors.Add(color);
        }

        private void Quad(int i)
        {
            indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
            indices.Add(i + 2); indices.Add(i + 1); indices.Add(i + 3);
        }

        private void Limb(Vector3 from, Vector3 to, float bottom, float top, int sides)
        {
            var axis = (to - from).Normalized();
            var u = axis.Cross(Math.Abs(axis.Y) > .9f ? Vector3.Right : Up).Normalized();
            var v = axis.Cross(u);
            for (int i = 0; i <= sides; i++)
            {
                float a = Mathf.Tau * i / sides;
                var n = u * Mathf.Cos(a) + v * Mathf.Sin(a);
                var tone = Bark.Darkened(R(.01f, .27f));
                if (i != 0) Quad(points.Count - 2);
                Vertex(from + n * bottom, n, Wood, tone.Darkened(.22f));
                Vertex(to + n * top, n, Wood, tone);
            }
        }

        // A spray lies along a branch. Normals fan outward rather than following the flat cutout.
        private void Spray(Vector3 from, Vector3 to, Vector3 half, Vector3 outward, Color tint)
        {
            const float low = (float)Crown / Side;
            var bend = half.Normalized() * .54f;
            var n = outward + .48f * Up;
            if ((to - from).Cross(half).Dot(n) > 0)
            {
                half = -half;
                bend = -bend;
            }
            Quad(points.Count);
            Vertex(from - half, n - bend, new(0, low), tint.Darkened(.34f));
            Vertex(to - half, n - bend + .35f * Up, new(0, 0), tint);
            Vertex(from + half, n + bend, new(1, low), tint.Darkened(.34f));
            Vertex(to + half, n + bend + .35f * Up, new(1, 0), tint);
        }

        private void Pine(bool detail)
        {
            Limb(-.46f * Up, 16.7f * Up, .31f, .04f, detail ? 9 : 4);
            if (detail)
            {
                for (int i = 0; i < 10; i++)
                {
                    var start = Up * R(1.3f, 5.6f);
                    Limb(start, start + Radial(i * Spiral) * R(.36f, 1.6f) - Up * .35f, .058f, .012f, 3);
                }
            }
            int count = detail ? 53 : 17;
            for (int i = 0; i < count; i++)
            {
                float t = (i + R(.15f, .88f)) / count;
                var dir = Radial(i * Spiral + R(-.2f, .2f));
                var left = dir.Cross(Up);
                var start = Up * (3.6f + 12.9f * t);
                float span = (.38f + 3.35f * Mathf.Pow(1 - t, .72f)) * R(.78f, 1.09f);
                var end = start + span * dir + Up * (R(-1.28f, -.24f) * (1 - t) + .76f * t);
                var color = new Color("395537").Lerp(new("66834b"), t).Darkened(R(0, .15f));
                if (detail)
                {
                    Limb(start, start.Lerp(end, .75f), .075f * (1 - t) + .018f, .022f, 3);
                    Spray(start, end, left * (.48f + .32f * span) + Up * R(-.63f, .63f), dir, color);
                    Spray(start, end - Up * .4f, Up * (.41f + .17f * span) + left * R(-.32f, .32f),
                        left, color.Darkened(.12f));
                }
                else
                {
                    Spray(start - Up * .9f, end + Up * 1.2f, left * (.59f + .49f * span), dir, color);
                }
            }
            for (int i = 0; i < 3; i++)
                Spray(14.1f * Up, 17.6f * Up, Radial(i * Spiral) * 1.18f,
                    Radial(i * Spiral + 1.57f), new("67854d"));
        }

        private void Broadleaf(bool detail, bool shrub)
        {
            // The shrub forks almost at ground level. Mature trees have a visible clear trunk.
            float h = shrub ? 1.72f : 11.7f;
            float radius = shrub ? 1.25f : 4.24f;
            var fork = h * (shrub ? .13f : .32f) * Up;
            Limb(-.4f * Up, fork, shrub ? .09f : .43f, shrub ? .07f : .28f, detail ? 8 : 4);
            int limbs = shrub ? 5 : detail ? 10 : 6;
            for (int i = 0; i < limbs; i++)
            {
                float t = i / (float)limbs;
                var dir = Radial(i * Spiral + R(-.28f, .28f));
                var side = dir.Cross(Up);
                var elbow = fork + h * t * .26f * Up + dir * radius * R(.2f, .47f);
                var center = dir * radius * (1 - .8f * t) * R(.57f, .94f) + h * (.46f + .33f * t) * Up;
                var tone = new Color(shrub ? "667539" : "577338")
                    .Lerp(new("a0ad50"), R(.02f, .31f) + t * .26f);
                if (detail)
                {
                    Limb(fork, elbow, shrub ? .05f : .18f, shrub ? .035f : .10f, 4);
                    Limb(elbow, center, shrub ? .035f : .105f, shrub ? .013f : .042f, 4);
                }
                int clusters = shrub ? 1 : detail ? 3 : 1;
                for (int k = 0; k < clusters; k++)
                {
                    var c = center + (k == 0 ? Vector3.Zero :
                        side * (k == 1 ? -.31f : .31f) * radius + Up * h * R(-.085f, .08f));
                    float w = radius * (shrub ? .61f : detail ? .43f : .76f) * R(.76f, 1.17f);
                    float v = h * (shrub ? .35f : detail ? .18f : .27f);
                    var basePoint = c - v * Up;
                    var tip = c + v * Up;
                    Spray(basePoint, tip + dir * w * .48f, side * w, dir, tone);
                    Spray(basePoint, tip + side * w * R(-.52f, .52f), dir * w, side, tone);
                    Spray(c - dir * w, c + dir * w + Up * v * .51f, side * w, Up, tone);
                }
            }
        }
    }
}
