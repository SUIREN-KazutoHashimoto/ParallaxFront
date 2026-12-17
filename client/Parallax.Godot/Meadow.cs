using Godot;
using static Godot.GeometryInstance3D;

namespace Parallax.Client;

internal static class Meadow
{
    // One small irregular tuft is instanced by patch. Close detail disappears at altitude.
    public static void Build(Node3D parent, Landscape world)
    {
        var random = new Random(7861);
        var clump = Clump(random);
        world.AddWind((ShaderMaterial)clump.SurfaceGetMaterial(0));
        Mesh stone = new SphereMesh { Radius = 1, Height = 2, RadialSegments = 6, Rings = 2,
            Material = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 1, MetallicSpecular = .12f } };
        float Pick(float min, float max) => Mathf.Lerp(min, max, random.NextSingle());
        for (int tile = -3; tile < 24; tile++)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                var grass = Batch(parent, clump, 1280, 55);
                var rocks = Batch(parent, stone, 320, 68);
                for (int i = 0; i < grass.InstanceCount; i++)
                {
                    float x = tile * 20 + random.NextSingle() * 20;
                    float edge = 3.12f + .23f * Mathf.Sin(x * .83f) + .17f * Mathf.Sin(x * 1.35f);
                    float distance = edge + Mathf.Pow(random.NextSingle(), 1.8f) * 23;
                    float z = world.RoadZ + side * distance;
                    float y = world.Height(x, z);
                    var size = Pick(.65f, 1.2f);
                    float dry = .48f + .21f * Mathf.Cos(x * .54f + z * .48f) + Pick(-.3f,.3f);
                    var color = new Color("657344").Lerp(new("c2ac6a"), dry);
                    float height = Pick(.5f, 1.45f) * Mathf.SmoothStep(2.93f, 4.85f, distance);
                    var basis = new Basis(Vector3.Up, Pick(0, Mathf.Tau)).Scaled(new(size, height, size));
                    if (Farmstead.Cultivated(x, z - world.RoadZ)) y -= 1;
                    grass.SetInstanceTransform(i, new(basis, new(x, y - .038f, z)));
                    grass.SetInstanceColor(i, color);
                }
                for (int i = 0; i < rocks.InstanceCount; i++)
                {
                    float x = tile * 20 + random.NextSingle() * 20;
                    float distance = i < 298 ? Pick(.0f, 3.7f) : Pick(4.5f, 24);
                    float z = world.RoadZ + side * distance;
                    float y = world.Height(x, z);
                    float size = i < 298 ? Pick(.015f, .06f) : Pick(.12f, .91f);
                    var color = new Color("5d5a4e").Lerp(new("96887b"), random.NextSingle());
                    var shape = new Vector3(1.2f, Pick(.29f, .65f), Pick(.46f, .88f)) * size;
                    var basis = new Basis(Vector3.Up, Pick(0, Mathf.Tau)).ScaledLocal(shape);
                    if (Farmstead.Cultivated(x, z - world.RoadZ) ||
                        (side > 0 && x is > -8 and < 130 && Math.Abs(distance - 7.3f) < 1.2f)) y -= 1.2f;
                    rocks.SetInstanceTransform(i, new(basis, new(x, y, z)));
                    rocks.SetInstanceColor(i, color);
                }
            }
        }
    }

    private static MultiMesh Batch(Node3D parent, Mesh mesh, int count, float distance)
    {
        var group = new MultiMesh
        {
            Mesh = mesh, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true, InstanceCount = count
        };
        parent.AddChild(new MultiMeshInstance3D
        {
            Multimesh = group, CastShadow = ShadowCastingSetting.Off,
            VisibilityRangeEnd = distance, VisibilityRangeEndMargin = 8
        });
        return group;
    }

    private static Mesh Clump(Random random)
    {
        List<Vector3> vertices = [], normals = [];
        List<Color> colors = [];
        List<int> indices = [];
        for (int i = 0; i < 39; i++)
        {
            float angle = random.NextSingle() * Mathf.Tau;
            var direction = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            var root = direction * random.NextSingle() * .38f;
            var width = new Vector3(-direction.Z, 0, direction.X) * (.003f + random.NextSingle() * .0058f);
            var stalk = Vector3.Up * (.11f + .28f * random.NextSingle());
            var tip = root + direction * .12f + stalk;
            var normal = (Vector3.Up + direction * .48f).Normalized();
            int a = vertices.Count;
            vertices.AddRange([root - width, root + width, tip]);
            normals.AddRange([normal, normal, normal]);
            colors.AddRange([new("6f7458"), new("726c49"), i % 5 == 0 ? new("efda96") : Colors.White]);
            indices.AddRange([a, a + 1, a + 2]);
        }
        var mesh = MeshFactory.Make([..vertices], [..normals], [..indices], [..colors]);
        mesh.SurfaceSetMaterial(0, new ShaderMaterial { Shader = GD.Load<Shader>("res://Sward.gdshader") });
        return mesh;
    }
}
