using Godot;

namespace Parallax.Client;

// The same render, metal, glazing and tile finishes used on the small coastal maps.
// Each village is a single static mesh. The station has distinct intact and fallen meshes.
internal static partial class CoastSettlements
{
    internal static void OperationPorts(Node3D world, Node3D intact, Node3D fallen, Texture2D grain)
    {
        var houses = new ShaderMaterial { Shader = GD.Load<Shader>("res://CoastCottage.gdshader") };
        houses.SetShaderParameter("grain", grain);
        var rng = new Random(351);
        var zinc = new Color("a3a5a0");
        var iron = new Color("474947");
        var concrete = new Color("a1927e");
        var cream = new Color("e1d9bb");
        var vermilion = new Color("cd4d28");
        var amber = new Color("ecae30");
        var glass = new Color("28434f");
        Vector3 Site(float x, float z) => new(x, OpLandscape.Height(x, z), z);
        void Beam(Batch batch, Vector3 from, Vector3 to, float thickness, Color paint)
        {
            var a = to - from;
            var b = a.Cross(Math.Abs(a.Normalized().Dot(Y)) > .98f ? X : Y).Normalized();
            var c = a.Cross(b).Normalized();
            batch.Block((from + to) * .5f, a, b * thickness, c * thickness, paint, Finish.Steel);
        }
        void Mast(Batch batch, Vector3 origin, float radius, int levels, Color paint)
        {
            var corners = new[] { X + Z, Z - X, -X - Z, X - Z };
            for (int j = 0; j < levels; j++)
            {
                var color = j % 2 == 0 ? paint : cream;
                float foot = radius * (1 - .78f * j / levels);
                float shoulder = radius * (1 - .78f * (j + 1) / levels);
                for (int i = 0; i < 4; i++)
                {
                    var a = origin + j * 3 * Y + corners[i] * foot;
                    var b = origin + (j + 1) * 3 * Y + corners[i] * shoulder;
                    var c = origin + (j + 1) * 3 * Y + corners[(i + 1) % 4] * shoulder;
                    Beam(batch, a, b, .144f, color);
                    Beam(batch, b, c, .10f, color);
                    Beam(batch, a, c, .09f, color);
                }
            }
            var top = origin + Y * (levels * 3);
            batch.Block(top + Y * .27f, X * .48f, Y * .54f, Z * .48f, vermilion);
            Beam(batch, top + Y * .54f, top + Y * 3.3f, .05f, iron);
        }

        var origin = Site(2048, 2048);
        var spans = new Batch { Floor = origin.Y };
        var ruins = new Batch { Floor = origin.Y };
        foreach (int side in new[] { -1, 1 })
        {
            // Wide portal with all load-bearing legs outside the road.
            var basePoint = origin + Z * (side * 21);
            foreach (int edge in new[] { -1, 1 })
            {
                var foot = basePoint + X * (edge * 4);
                foreach (var mesh in new[] { spans, ruins })
                {
                    mesh.Block(foot + Y * .32f, X * 2.8f, Y * 1.33f, Z * 2.5f, concrete, Finish.Masonry);
                    mesh.Block(foot + Y * 1.16f, X * 2, Y * .4f, Z * 1.88f, iron);
                }
                var shoulder = foot - X * (edge * 1.38f) + Y * 13;
                Beam(spans, foot + Y * 1.36f, shoulder, 1, vermilion);
                Beam(ruins, foot + Y * 1.36f, foot + Y * (2.5f + rng.NextSingle() * 4) - X * edge, 1, iron);
                Beam(spans, shoulder - Y * 5, shoulder - Z * 6 * side, .62f, cream);
            }
            for (int i = 0; i < 3; i++)
                Beam(spans, basePoint + Y * (2 + 3 * i) + X * 3.4f, basePoint + Y * (5 + 3 * i) - X * 3.4f, .19f, iron);
            spans.Block(origin + Y * 15 + X * 2.55f * side, X * .64f, Y * 1.16f, Z * 46, vermilion, Finish.Steel);
            spans.Block(origin + Y * 12.6f + X * 2.55f * side, X * .64f, Y * .68f, Z * 46, vermilion, Finish.Steel);
            for (int i = -8; i < 8; i++)
            {
                var a = origin + X * 2.55f * side + Z * (i * 2.8f);
                Beam(spans, a + Y * (i % 2 == 0 ? 15 : 12.6f), a + Z * 2.8f + Y * (i % 2 == 0 ? 12.6f : 15), .24f, cream);
                Beam(spans, a + Y * 15.25f, a + Y * 16.5f, .054f, amber);
            }
            Beam(spans, origin + X * 2.55f * side + Y * 16.5f + Z * 22.4f,
                origin + X * 2.55f * side + Y * 16.5f - Z * 22.4f, .075f, amber);
            for (int i = 0; i < 44; i++)
            {
                float a = rng.NextSingle() * Mathf.Tau;
                var center = basePoint + X * (rng.NextSingle() * 15 - 7.5f) + Z * (rng.NextSingle() * 11 - 5.5f);
                var across = X * Mathf.Cos(a) + Z * Mathf.Sin(a);
                var along = across.Cross(Y);
                ruins.Block(center + Y * .17f, across * (.2f + rng.NextSingle() * .54f),
                    Y * (.34f + rng.NextSingle()), along * (.49f + rng.NextSingle() * 4) + Y * (rng.NextSingle() - .5f),
                    i % 6 == 0 ? vermilion.Darkened(.42f) : iron, Finish.Masonry);
            }
        }
        spans.Block(origin + Y * 15.36f, X * 5, Y * .25f, Z * 44.8f, zinc, Finish.Steel);
        var cabin = origin + Y * 15.53f;
        spans.Block(cabin + Y * 1.52f, X * 6, Y * 3, Z * 7, cream, Finish.Steel);
        spans.Block(cabin + Y * 3.16f, X * 6.76f, Y * .32f, Z * 7.8f, iron);
        for (int i = -2; i <= 2; i++)
            spans.Block(cabin + Y * 1.93f + Z * (1.29f * i), X * 6.09f, Y * 1.6f, Z * 1.18f, glass, Finish.Glass);
        Mast(spans, cabin + Y * 3.32f, 1.38f, 7, vermilion);
        spans.Mount(intact, "Beacon", houses);
        ruins.Mount(fallen, "Debris", houses);

        foreach (int side in new[] { -1, 1 })
        {
            var harbor = new Batch();
            int home = 2048 + side * 948;
            Color team = side < 0 ? new("1ab4cd") : new("eb5031");
            foreach (int z in new[] { 1660, 2440 })
            {
                var dock = Site(home, z);
                Mast(harbor, dock, 2.42f, 10, team);
                for (int k = 0; k < 5; k++)
                {
                    int x = home + (14 + k * 10) * side;
                    var shed = Site(x, z);
                    harbor.Block(shed + Y * 1.45f, X * 8, Y * 5, Z * 15, zinc, Finish.Steel);
                    harbor.Block(shed + Y * 4, X * 8.4f, Y * .31f, Z * 15.4f, team, Finish.Steel);
                    foreach (int end in new[] { -1, 1 })
                        harbor.Block(shed + Y * 1.37f + end * Z * 7.54f, X * 5, Y * 3, Z * .15f, iron, Finish.Siding);
                }
            }
            var port = new Vector3(home, 1.6f, 2560);
            harbor.Block(port + Z * 16, X * 58, Y * 1.06f, Z * 44, concrete, Finish.Masonry);
            for (int i = -3; i <= 3; i++)
            for (int j = 0; j <= 3; j++)
            {
                var pier = port + X * (i * 9) + Z * (j * 12);
                harbor.Block(pier - Y * 4, X * 1.21f, Y * 8, Z * 1.21f, iron);
                if (j == 3) continue;
                harbor.Block(pier + Y * 1.72f, X * 6.14f, Y * 2.68f, Z * 2.82f, i % 3 == 0 ? team : zinc, Finish.Steel);
            }
            harbor.Mount(world, "Port" + home, houses);
        }

        foreach (int x in new[] { 684, 1300, 1728, 2380, 2970, 3500 })
        {
            var village = new Batch();
            int z = x % 3 == 0 ? 2510 : 1542;
            for (int i = -4; i <= 4; i++)
            for (int j = -1; j <= 1; j += 2)
            {
                var p = Site(x + i * 18 + rng.Next(-3, 4), z + j * 16 + rng.Next(-4, 5));
                village.Floor = p.Y;
                float h = rng.Next(4) == 0 ? 6 : 3.4f;
                float w = 4 + rng.NextSingle() * 2;
                Color wall = i % 2 == 0 ? cream : new("c39a78");
                Color tile = i % 3 == 0 ? new("644941") : new("974d38");
                village.Block(p + Y * (h * .5f - .8f), X * (2 * w), Y * (h + 1.6f), Z * 7, wall, Finish.Render);
                foreach (int side in new[] { -1, 1 })
                {
                    village.Block(p + Y * (h + 1) + Z * (1.9f * side), X * (2 * w + 1),
                        Y * .25f, Z * (3.92f * side) - Y * 2.36f, tile, Finish.Tile);
                    var point = p + Y * h + X * side * w;
                    village.Face(point - Z * 3.5f, point + Z * 3.5f, point + Y * 2.11f,
                        point + Y * 2.11f, X * side, wall, Finish.Render);
                    for (int k = -1; k <= 1; k++)
                        village.Block(p + Y * (h - 1.43f) + X * (k * 2.81f) + Z * side * 3.56f,
                            X * 1.2f, Y * 1.34f, Z * .14f, glass, Finish.Glass);
                }
                village.Block(p + Y * (h + 2.2f) + X * 2.57f, X * .81f, Y * 2.13f, Z * .81f, concrete, Finish.Masonry);
            }
            village.Mount(world, "Village" + x, houses);
        }
    }
}
