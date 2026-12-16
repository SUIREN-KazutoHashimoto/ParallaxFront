using Godot;
using Parallax.Core.Fields;

namespace Parallax.Client;

internal static partial class Forest
{
    public static void PlantField(Node3D parent, Archipelago world, FieldScenario scenario, TerrainFinish ground)
    {
        var map = scenario.Map;
        if (!map.Land.Contains(true)) return;
        var shade = new CanopyShade((int)world.Width, (int)world.Depth);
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
        world.AddWind(needle);
        world.AddWind(leaf);
        var pine = new PlantMesh().Build(Kind.Pine, true, needle);
        var distantPine = new PlantMesh().Build(Kind.Pine, false, needle);
        var beech = new PlantMesh().Build(Kind.Beech, true, leaf);
        var distantBeech = new PlantMesh().Build(Kind.Beech, false, leaf);
        var shrub = new PlantMesh().Build(Kind.Shrub, true, leaf);
        var stone = FieldRock(world, scenario.Environment.Weather == "rain");
        var grass = FieldGrass();
        world.AddWind((ShaderMaterial)grass.SurfaceGetMaterial(0));
        int clumps = Math.Clamp(66000 / map.Land.Count(cell => cell), 4, 58);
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

        Plant Instance(Vector3 foot, Vector3 scale, Color color, Vector2 slope = default)
        {
            var basis = new Basis(Vector3.Up, Pick(0, Mathf.Tau)).ScaledLocal(scale);
            if (slope != Vector2.Zero)
            {
                // Shear the roots onto the actual triangle while keeping stalks upright.
                var bedding = new Basis(new Vector3(1, slope.X, 0), Vector3.Up, new Vector3(0, slope.Y, 1));
                basis = bedding * basis;
            }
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
                    if (CoastSettlements.Cleared(world, tx, tz)) continue;
                    if (ty < world.Sea + 1.22f) continue;
                    float size = Pick(.35f, lane ? .61f : .84f);
                    var tint = new Color(Pick(.76f, 1), Pick(.83f, 1), Pick(.70f, .98f));
                    var trees = rng.NextSingle() < type ? pines : beeches;
                    trees.Add(Instance(new(tx, ty - .12f, tz), new Vector3(Pick(.84f, 1.24f), 1, 1) * size, tint));
                }

                // Each outcrop has a larger core and a scatter of smaller stones or scrub.
                float cx = x + Pick(-6, 6), cz = z + Pick(-6, 6);
                float dryHeight = world.Height(cx, cz) - world.Sea;
                bool stony = dryHeight < 2.25f || rng.NextSingle() < .31f;
                int count = rng.Next(2, stony ? 9 : 5);
                for (int n = 0; n < count; n++)
                {
                    float tx = cx + Pick(-1.9f, 1.9f), tz = cz + Pick(-1.9f, 1.9f);
                    if (lane && (Math.Abs(tx - x) < 1.85f || Math.Abs(tz - z) < 1.85f)) continue;
                    float y = world.Height(tx, tz, out var slope);
                    if (CoastSettlements.Cleared(world, tx, tz)) continue;
                    if ((stony || slope.LengthSquared() > .24f) && y > world.Sea - .58f)
                    {
                        float scale = n == 0 ? Pick(.68f, 1.66f) : Pick(.16f, .67f);
                        var color = new Color("706d61").Lerp(new("afaa95"), rng.NextSingle());
                        stones.Add(Instance(new(tx, y - .05f, tz),
                            new Vector3(1.27f, Pick(.49f, .90f), Pick(.55f, .99f)) * scale, color,
                            slope.LimitLength(.45f) * .59f));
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
                    float y = world.Height(tx, tz, out var slope);
                    if (CoastSettlements.Cleared(world, tx, tz)) continue;
                    if (y < world.Sea + .92f || slope.LengthSquared() > .66f ||
                        lane && Math.Abs(tx - x) < 1.55f && Math.Abs(tz - z) < 1.55f)
                        continue;
                    float dry = .45f + grove.GetNoise2D(tx * 2.2f, tz * 2.2f);
                    if (dry > .91f) continue;
                    var tint = new Color("758746").Lerp(new("d6b777"), Mathf.Clamp(dry, 0, 1));
                    float spread = Pick(.76f, 1.31f);
                    blades.Add(Instance(new(tx, y - .041f, tz), new(spread, Pick(.56f, 1.23f), spread), tint, slope));
                }
            }
            shade.Stamp(pines, 4.3f, .40f);
            shade.Stamp(beeches, 5.2f, .46f);
            shade.Stamp(stones, 1.67f, .56f);
            shade.Stamp(shrubs, 1.89f, .44f);
            Draw(pines, pine, 170, distantPine);
            Draw(beeches, beech, 170, distantBeech);
            Draw(shrubs, shrub, 219);
            Draw(stones, stone, 219);
            if (blades.Count == 0) continue;
            var tufts = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true, Mesh = grass, InstanceCount = blades.Count
            };
            for (int k = 0; k < blades.Count; k++)
            {
                tufts.SetInstanceTransform(k, blades[k].Transform);
                tufts.SetInstanceColor(k, blades[k].Tint);
            }
            root.AddChild(new MultiMeshInstance3D
            {
                Multimesh = tufts, VisibilityRangeEnd = 109, VisibilityRangeEndMargin = 4,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
        ground.SetShade(shade.Texture());
    }

    // An immobile, one-texel-per-metre sky occlusion mask. It survives beyond the
    // shadow cascades. Never include participants or change the simulation grid.
    private sealed class CanopyShade(int width, int depth)
    {
        private readonly byte[] mask = new byte[width * depth];

        public void Stamp(List<Plant> plants, float radius, float weight)
        {
            foreach (var p in plants)
            {
                var center = p.Transform.Origin;
                float x = center.X + Archipelago.Spacing * .5f - .5f;
                float z = center.Z + Archipelago.Spacing * .5f - .5f;
                float r = Math.Max(1.15f, radius * p.Transform.Basis.X.Length());
                int endX = Math.Min(width - 1, (int)(x + r)), endZ = Math.Min(depth - 1, (int)(z + r));
                for (int j = Math.Max(0, (int)(z - r)); j <= endZ; j++)
                for (int i = Math.Max(0, (int)(x - r)); i <= endX; i++)
                {
                    float u = 1 - ((i - x) * (i - x) + (j - z) * (j - z)) / (r * r);
                    if (u <= 0) continue;
                    int k = j * width + i;
                    mask[k] += (byte)((255 - mask[k]) * weight * u * u);
                }
            }
        }

        public ImageTexture Texture()
        {
            using var image = Image.CreateFromData(width, depth, false, Image.Format.R8, mask);
            image.GenerateMipmaps();
            return ImageTexture.CreateFromImage(image);
        }
    }

    private static ArrayMesh FieldRock(Archipelago world, bool rain)
    {
        // A low, weathered outcrop with an asymmetric crown and broken, slanting faces.
        var random = new Random(552);
        const int sides = 7;
        Vector3[] roots = new Vector3[sides], ledges = new Vector3[sides], cap = new Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            float angle = Mathf.Tau * i / sides + random.NextSingle() * .21f;
            var radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (.76f + random.NextSingle() * .39f);
            roots[i] = radial * .8f - Vector3.Up * .75f;
            ledges[i] = radial + Vector3.Up * (.10f + random.NextSingle() * .34f);
            cap[i] = radial * (.39f + random.NextSingle() * .32f)
                + new Vector3(.15f, .72f + radial.X * .21f + random.NextSingle() * .22f, .08f);
        }
        List<Vector3> points = [], normals = [];
        List<Color> colors = [];
        List<int> indices = [];
        void Face(Vector3 a, Vector3 b, Vector3 c)
        {
            var normal = (c - a).Cross(b - a).Normalized();
            foreach (var p in new[] { a, b, c })
            {
                indices.Add(points.Count);
                points.Add(p);
                normals.Add(normal.Lerp(p.Normalized(), .28f).Normalized());
                colors.Add(Colors.White.Darkened(.26f * (1 - Mathf.Clamp(p.Y, 0, 1))));
            }
        }
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides;
            Face(roots[i], roots[j], ledges[i]);
            Face(ledges[i], roots[j], ledges[j]);
            Face(ledges[i], ledges[j], cap[i]);
            Face(cap[i], ledges[j], cap[j]);
            Face(cap[i], cap[j], new(.12f, .89f, .15f));
        }
        var mesh = MeshFactory.Make([..points], [..normals], [..indices], [..colors]);
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://ArchipelagoGround.gdshader") };
        material.SetShaderParameter("grain", world.Grain);
        material.SetShaderParameter("sea_level", world.Sea);
        material.SetShaderParameter("rain", rain ? 1f : 0f);
        material.SetShaderParameter("outcrop", true);
        material.SetShaderParameter("loam", SoilDetail.Get());
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    private static Mesh FieldGrass()
    {
        var random = new Random(363);
        List<Vector3> points = [], normals = [];
        List<Color> colors = [];
        List<int> indices = [];
        var cluster = Vector3.Zero;
        for (int i = 0; i < 35; i++)
        {
            float angle = random.NextSingle() * Mathf.Tau;
            var dir = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            if (i % 5 == 0) cluster = dir * random.NextSingle() * .92f;
            var foot = cluster + dir * random.NextSingle() * .25f;
            var width = dir.Cross(Vector3.Up) * (.0045f + random.NextSingle() * .009f);
            var tip = foot + dir * .16f + Vector3.Up * (.15f + random.NextSingle() * .22f);
            int index = points.Count;
            points.AddRange([foot - width, foot + width, tip]);
            normals.AddRange([Vector3.Up, Vector3.Up, Vector3.Up]);
            colors.AddRange([new("787443"), new("75734a"), i % 7 == 0 ? new("ffdf95") : Colors.White]);
            indices.AddRange([index, index + 1, index + 2]);
        }
        var mesh = MeshFactory.Make([..points], [..normals], [..indices], [..colors]);
        mesh.SurfaceSetMaterial(0, new ShaderMaterial { Shader = GD.Load<Shader>("res://Sward.gdshader") });
        return mesh;
    }
}
