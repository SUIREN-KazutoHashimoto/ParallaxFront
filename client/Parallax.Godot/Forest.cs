using Godot;

namespace Parallax.Client;

/// <summary>Decorative plantings in world metres. All variation uses a private seed.</summary>
internal static partial class Forest
{
    private enum Kind { Pine, Beech, Shrub }
    private readonly record struct Plant(Transform3D Transform, Color Tint);

    public static Node3D Create(Func<float, float, float> height, float roadZ, int seed, Action<ShaderMaterial> animate)
    {
        var root = new Node3D { Name = "Forest" };
        var random = new Random(seed);
        float Between(float a, float b) => Mathf.Lerp(a, b, random.NextSingle());
        var patches = new Dictionary<(int X, int Z, Kind Species), List<Plant>>();
        using var stand = new FastNoiseLite
        {
            Seed = seed, Frequency = .0085f, NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth,
            FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 3
        };

        void Place(Kind kind, float x, float dz, float size)
        {
            bool shrub = kind == Kind.Shrub;
            if (x < -320 || x > 720 || Math.Abs(dz) > 420 || Math.Abs(dz) < (shrub ? 7 : 14)) return;
            float z = roadZ + dz;
            float width = size * Between(.82f, 1.23f);
            var basis = new Basis(Vector3.Up, Between(0, Mathf.Tau))
                .Scaled(new Vector3(width, size, width * Between(.87f, 1.12f)));
            var position = new Vector3(x, height(x, z) - .09f, z);
            var tint = new Color(Between(.78f, 1), Between(.82f, 1), Between(.77f, 1));
            if (Farmstead.Cultivated(x, dz)) return;
            var key = (Mathf.FloorToInt(x / 96), Mathf.FloorToInt(dz / 96), kind);
            if (!patches.TryGetValue(key, out var list)) patches[key] = list = [];
            list.Add(new(new(basis, position), tint));
        }

        // Jitter the sampling grid, then thin it using two independent fields for groves and species.
        for (int ix = -320; ix < 720; ix += 6)
        for (int iz = -420; iz < 420; iz += 6)
        {
            float x = ix + Between(.5f, 5.5f), z = iz + Between(.5f, 5.5f);
            if (Math.Abs(z) < 14 || x > 720) continue;
            float cover = Mathf.SmoothStep(-.13f, .36f, stand.GetNoise2D(x, z));
            float density = .013f + .66f * cover * cover;
            if (z > 0 && x is > -60 and < 460)
                density *= .018f + .90f * Mathf.SmoothStep(70, 130, z);
            if (random.NextSingle() > density) continue;
            float conifers = .57f + .85f * stand.GetNoise2D(1.8f * x + 710, 1.8f * z);
            var kind = random.NextSingle() < conifers ? Kind.Pine : Kind.Beech;
            float size = Between(.55f, 1.2f) * Mathf.Lerp(.56f, 1, Mathf.SmoothStep(15, 56, Math.Abs(z)));
            Place(kind, x, z, size);
        }

        // A broken forest edge, with a few young trees on the near side of the lane.
        foreach (int start in new[] { 14, 53, 91, 168, 248, 330, 395 })
        {
            float edge = Between(18, 32);
            for (int i = 0; i < 6; i++)
                Place(i == 2 ? Kind.Beech : Kind.Pine, start + Between(-9, 9),
                    -edge + Between(-7, 4), Between(.29f, .81f));
        }
        foreach (int start in new[] { 29, 134, 281, 371 })
        {
            Place(Kind.Pine, start, Between(17, 24), Between(.25f, .41f));
            Place(Kind.Pine, start + 5, Between(24, 32), Between(.32f, .53f));
            Place(Kind.Beech, start + 9, Between(27, 35), Between(.41f, .61f));
        }

        for (int i = 0; i < 185; i++)
        {
            float x = Between(-68, 468);
            float z = Between(9, 90) * (random.NextSingle() < .58f ? -1 : 1);
            int count = random.Next(2, 7);
            for (int j = 0; j < count; j++)
                Place(Kind.Shrub, x + Between(-4, 4), z + Between(-2.3f, 2.3f), Between(.32f, 1.15f));
        }

        var needle = Foliage(true);
        var leaf = Foliage(false);
        animate(needle);
        animate(leaf);
        foreach (Kind kind in Enum.GetValues<Kind>())
        {
            var material = kind == Kind.Pine ? needle : leaf;
            var detailed = new PlantMesh().Build(kind, true, material);
            var simplified = kind == Kind.Shrub ? null : new PlantMesh().Build(kind, false, material);
            foreach (var (key, plants) in patches)
            {
                if (key.Species != kind) continue;
                // Give both levels exactly the same bounds so they switch at the same distance.
                var box = new Aabb(plants[0].Transform.Origin, Vector3.Zero);
                foreach (var plant in plants) box = box.Expand(plant.Transform.Origin);
                box = box.Grow(8);
                box.Size += 20 * Vector3.Up;
                float distance = kind == Kind.Shrub ? 205 : 155;
                Batch(root, detailed, plants, box, 0, distance);
                if (simplified != null) Batch(root, simplified, plants, box, distance, 0);
            }
        }
        return root;
    }

    private static void Batch(Node3D parent, Mesh mesh, List<Plant> plants, Aabb bounds, float near, float far)
    {
        var group = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true, Mesh = mesh, InstanceCount = plants.Count
        };
        for (int i = 0; i < plants.Count; i++)
        {
            group.SetInstanceTransform(i, plants[i].Transform);
            group.SetInstanceColor(i, plants[i].Tint);
        }
        parent.AddChild(new MultiMeshInstance3D
        {
            Multimesh = group, CustomAabb = bounds,
            VisibilityRangeBegin = near, VisibilityRangeEnd = far,
            VisibilityRangeBeginMargin = 0, VisibilityRangeEndMargin = 0,
            CastShadow = near == 0 ? GeometryInstance3D.ShadowCastingSetting.On :
                GeometryInstance3D.ShadowCastingSetting.Off
        });
    }
}
