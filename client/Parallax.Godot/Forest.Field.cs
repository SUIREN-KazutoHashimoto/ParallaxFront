using Godot;
using Parallax.Core.Fields;

namespace Parallax.Client;

internal static partial class Forest
{
    public static void PlantField(Node3D parent, Archipelago world, FieldScenario scenario)
    {
        var map = scenario.Map;
        if (!map.Land.Contains(true)) return;
        var root = new Node3D { Name = "Grove" };
        parent.AddChild(root);
        var rng = new Random(scenario.Generation.Seed ^ 0x564547);
        float Pick(float lo, float hi) => Mathf.Lerp(lo, hi, rng.NextSingle());
        using var grove = new FastNoiseLite
        {
            Seed = scenario.Generation.Seed ^ 731, Frequency = .012f, FractalOctaves = 3
        };
        var needle = Foliage(true);
        var leaf = Foliage(false);
        var pine = new PlantMesh().Build(Kind.Pine, true, needle);
        var distantPine = new PlantMesh().Build(Kind.Pine, false, needle);
        var beech = new PlantMesh().Build(Kind.Beech, true, leaf);
        var distantBeech = new PlantMesh().Build(Kind.Beech, false, leaf);
        var shrub = new PlantMesh().Build(Kind.Shrub, true, leaf);
        var stone = new SphereMesh
        {
            Radius = 1, Height = 2, RadialSegments = 7, Rings = 3,
            Material = new StandardMaterial3D
                { VertexColorUseAsAlbedo = true, Roughness = .96f, MetallicSpecular = .09f }
        };
        var grass = FieldGrass();
        int clumps = Math.Clamp(59000 / map.Land.Length, 3, 20);
        const int span = 8;
        const float step = Archipelago.Spacing;

        void Draw(List<Plant> group, Mesh mesh, float range, Mesh? distant = null)
        {
            if (group.Count == 0) return;
            var box = new Aabb(group[0].Transform.Origin, Vector3.Zero);
            foreach (var plant in group) box = box.Expand(plant.Transform.Origin);
            box = box.Grow(5);
            if (distant != null) box.Size += Vector3.Up * 13;
            Batch(root, mesh, group, box, 0, range);
            if (distant != null) Batch(root, distant, group, box, range, 0);
        }

        Plant Instance(Vector3 foot, Vector3 scale, Color color)
        {
            var basis = new Basis(Vector3.Up, Pick(0, Mathf.Tau)).ScaledLocal(scale);
            return new(new(basis, foot), color);
        }

        for (int a = 0; a < map.Width; a += span)
        for (int b = 0; b < map.Depth; b += span)
        {
            List<Plant> pines = [], beeches = [], shrubs = [], stones = [], blades = [];
            for (int i = a; i < Math.Min(a + span, map.Width); i++)
            for (int j = b; j < Math.Min(b + span, map.Depth); j++)
            {
                int k = j * map.Width + i;
                if (!map.Land[k]) continue;
                float x = i * step, z = j * step;
                bool lane = scenario.Regions.Ground[k];
                float forest = Mathf.SmoothStep(-.15f, .34f, grove.GetNoise2D(x, z));
                float cover = .025f + .79f * forest * forest;
                float type = .49f + .94f * grove.GetNoise2D(x + 442, z - 355);
                // Trees grow between vehicle paths. Stands are denser outside the ground region.
                for (int t = 0; t < (lane ? 1 : 3); t++)
                {
                    if (rng.NextSingle() > cover) continue;
                    float tx = x + Pick(3.8f, 7.8f) * (rng.Next(2) == 0 ? -1 : 1);
                    float tz = z + Pick(3.8f, 7.8f) * (rng.Next(2) == 0 ? -1 : 1);
                    float ty = world.Height(tx, tz);
                    if (ty < world.Sea + 1.22f) continue;
                    float size = Pick(.35f, lane ? .61f : .84f);
                    var tint = new Color(Pick(.76f, 1), Pick(.83f, 1), Pick(.70f, .98f));
                    var trees = rng.NextSingle() < type ? pines : beeches;
                    trees.Add(Instance(new(tx, ty - .12f, tz), new Vector3(Pick(.84f, 1.24f), 1, 1) * size, tint));
                }

                // Each outcrop has a larger core and a scatter of smaller stones or scrub.
                float cx = x + Pick(-6, 6), cz = z + Pick(-6, 6);
                float dryHeight = world.Height(cx, cz) - world.Sea;
                bool stony = dryHeight < 1.75f || rng.NextSingle() < .24f;
                int count = rng.Next(1, stony ? 6 : 4);
                for (int n = 0; n < count; n++)
                {
                    float tx = cx + Pick(-1.9f, 1.9f), tz = cz + Pick(-1.9f, 1.9f);
                    if (lane && (Math.Abs(tx - x) < 2.1f || Math.Abs(tz - z) < 2.1f)) continue;
                    float y = world.Height(tx, tz);
                    if (stony && y > world.Sea - .45f)
                    {
                        float scale = n == 0 ? Pick(.47f, 1.52f) : Pick(.14f, .61f);
                        var color = new Color("625d55").Lerp(new("b6ab91"), rng.NextSingle());
                        stones.Add(Instance(new(tx, y - .07f, tz),
                            new Vector3(1.12f, Pick(.42f, .86f), Pick(.57f, .96f)) * scale, color));
                    }
                    else if (y > world.Sea + .95f && rng.NextSingle() < .48f + forest * .48f)
                    {
                        shrubs.Add(Instance(new(tx, y - .12f, tz),
                            Vector3.One * Pick(.34f, .89f), new(.91f, Pick(.78f, 1), .81f)));
                    }
                }

                for (int n = 0; n < clumps; n++)
                {
                    float tx = x + Pick(-7.9f, 7.9f), tz = z + Pick(-7.9f, 7.9f);
                    float y = world.Height(tx, tz);
                    if (y < world.Sea + 1.14f || lane && Math.Abs(tx - x) < 1.9f && Math.Abs(tz - z) < 1.9f)
                        continue;
                    float dry = .43f + grove.GetNoise2D(tx * 3, tz * 3);
                    if (dry > .84f) continue;
                    var tint = new Color("657b3f").Lerp(new("c3aa66"), Mathf.Clamp(dry, 0, 1));
                    blades.Add(Instance(new(tx, y - .063f, tz), new(1, Pick(.53f, 1.37f), 1), tint));
                }
            }
            Draw(pines, pine, 170, distantPine);
            Draw(beeches, beech, 170, distantBeech);
            Draw(shrubs, shrub, 219);
            Draw(stones, stone, 285);
            Draw(blades, grass, 123);
        }
    }

    private static Mesh FieldGrass()
    {
        var random = new Random(363);
        List<Vector3> points = [], normals = [];
        List<Color> colors = [];
        List<int> indices = [];
        for (int i = 0; i < 46; i++)
        {
            float angle = random.NextSingle() * Mathf.Tau;
            var dir = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            var foot = dir * random.NextSingle() * .66f;
            var width = dir.Cross(Vector3.Up) * (.012f + random.NextSingle() * .023f);
            var tip = foot + dir * .21f + Vector3.Up * (.18f + random.NextSingle() * .35f);
            int index = points.Count;
            points.AddRange([foot - width, foot + width, tip]);
            normals.AddRange([Vector3.Up, Vector3.Up, Vector3.Up]);
            colors.AddRange([new("59573b"), new("585943"), i % 7 == 0 ? new("ffdf95") : Colors.White]);
            indices.AddRange([index, index + 1, index + 2]);
        }
        var mesh = MeshFactory.Make([..points], [..normals], [..indices], [..colors]);
        mesh.SurfaceSetMaterial(0, new ShaderMaterial { Shader = GD.Load<Shader>("res://Sward.gdshader") });
        return mesh;
    }
}
