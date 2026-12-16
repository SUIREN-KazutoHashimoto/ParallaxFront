using Godot;

namespace Parallax.Client;

/// <summary>The visual scale and relief never feed back into the fixed marker-v1 rules.</summary>
internal sealed class Landscape
{
    public const float Scale = 4;
    private readonly FastNoiseLite noise = new()
    {
        Seed = 363, Frequency = .0044f, FractalOctaves = 5,
        FractalGain = .49f, NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth
    };
    private readonly FastNoiseLite ridge = new()
    {
        Seed = 34, Frequency = .00052f, FractalOctaves = 5, FractalGain = .41f,
        FractalType = FastNoiseLite.FractalTypeEnum.Ridged
    };
    public float RoadZ { get; }
    public ImageTexture Grain { get; } = NoiseMap();

    private GroundCover? cover;
    private TerrainFinish ground = null!;
    private DirectionalLight3D sun = null!;
    private readonly List<ShaderMaterial> wind = [];
    internal void AddWind(ShaderMaterial material) => wind.Add(material);
    public void UpdateDisplay(Vector3 eye, double elapsed, bool light)
    {
        foreach (var shader in wind) shader.SetShaderParameter("display_time", (float)elapsed);
        ground.Update(light);
        cover?.Update(eye, elapsed, light);
        if (sun.ShadowEnabled == light) sun.ShadowEnabled = !light;
    }

    private readonly float[] xs = Axis(200, true), zs;
    private readonly float[,] meshHeights;

    public Landscape(float roadZ)
    {
        RoadZ = roadZ;
        zs = Axis(roadZ, false);
        meshHeights = new float[xs.Length, zs.Length];
        for (int i = 0; i < xs.Length; i++)
            for (int j = 0; j < zs.Length; j++) meshHeights[i, j] = Relief(xs[i], zs[j]);
    }

    private static int Segment(float[] axis, float value)
    {
        int index = Array.BinarySearch(axis, value);
        return Math.Clamp(index < 0 ? ~index - 1 : index, 0, axis.Length - 2);
    }

    // Linear interpolation on the rendered triangle, including its coarse, distant edges.
    public float Height(float x, float z)
    {
        int i = Segment(xs, x), j = Segment(zs, z);
        float u = (x - xs[i]) / (xs[i + 1] - xs[i]);
        float v = (z - zs[j]) / (zs[j + 1] - zs[j]);
        return (1 - Math.Max(u, v)) * meshHeights[i, j]
            + Math.Min(u, v) * meshHeights[i + 1, j + 1]
            + (u > v ? (u - v) * meshHeights[i + 1, j] : (v - u) * meshHeights[i, j + 1]);
    }

    private float Relief(float x, float z)
    {
        float d = Math.Abs(z - RoadZ);
        float distance = new Vector2(x - 200, z - RoadZ).Length();
        float road = 1.45f * Mathf.Sin(.022f * x + .4f) + 2.6f * Mathf.Sin(.0095f * x);
        float rise = Mathf.SmoothStep(3.8f, 76, d);
        float foot = Mathf.SmoothStep(230, 980, distance);
        float slope = Mathf.SmoothStep(540, 2450, distance);
        float mountains = slope > 0 ? slope * (120 + 295 * ridge.GetNoise2D(x, z)) : 0;
        float hills = noise.GetNoise2D(x, z) * (4 + 29 * rise + 37 * foot);
        float blend = Mathf.Max(Mathf.SmoothStep(3.5f, 30, d), Mathf.SmoothStep(214, 365, Math.Abs(x - 200)));
        return road + (.15f * Mathf.SmoothStep(2.9f, 4.2f, d)) + blend * (hills + 6 * rise + 38 * foot + mountains);
    }

    public void Build(Node3D parent)
    {
        cover = new GroundCover(parent, Height,
            (x, z, y) => Math.Abs(z - RoadZ) > 3.35f && !Farmstead.Cultivated(x, z - RoadZ), 4113);
        var surface = new ShaderMaterial { Shader = GD.Load<Shader>("res://Ground.gdshader") };
        var grain = Grain;
        surface.SetShaderParameter("grain", grain);
        surface.SetShaderParameter("road_z", RoadZ);
        ground = new(surface, grain, RoadZ, road: true);
        var skyMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://HighlandSky.gdshader") };
        skyMaterial.SetShaderParameter("cloud_noise", grain);
        var sky = new Sky { SkyMaterial = skyMaterial, RadianceSize = Sky.RadianceSizeEnum.Size128 };
        parent.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Sky,
                Sky = sky,
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new("bed1e4"),
                AmbientLightEnergy = .37f,
                ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
                FogEnabled = true,
                FogLightColor = new("a2b4c7"),
                FogLightEnergy = .55f,
                FogSunScatter = .006f,
                FogDensity = .00045f,
                FogSkyAffect = .05f,
                TonemapMode = Godot.Environment.ToneMapper.Filmic,
                TonemapExposure = 1.06f
            }
        });
        sun = new DirectionalLight3D
        {
            LightColor = new("fff1dc"),
            LightEnergy = .69f,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 260,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowSplit1 = .21f,
            DirectionalShadowBlendSplits = true,
            ShadowBias = .075f,
            ShadowNormalBias = 1.1f
        };
        parent.AddChild(sun);
        sun.Basis = Basis.LookingAt(new Vector3(.43f, -.66f, -.72f).Normalized(), Vector3.Up);
        // Chunk the irregular grid for frustum culling. Neighbor chunks share vertex heights and normals.
        for (int i = 0; i < xs.Length - 1; i += 60)
        for (int j = 0; j < zs.Length - 1; j += 60)
        {
            var patch = Patch(xs[i..Math.Min(i + 61, xs.Length)], zs[j..Math.Min(j + 61, zs.Length)]);
            ground.Mount(parent, new MeshInstance3D { Mesh = patch });
        }
    }

    private static ImageTexture NoiseMap()
    {
        using var source = new FastNoiseLite
        {
            Seed = 207, Frequency = .016f, FractalOctaves = 7, FractalGain = .6f,
            NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth
        };
        using var image = source.GetSeamlessImage(512, 512, false, false, .25f);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    private static float[] Axis(float center, bool along)
    {
        List<float> positions = [center];
        for (float d = 0; d < 4608;)
        {
            d += d < 12 && !along ? .5f : d < 64 && !along ? 2 :
                d < 224 && along ? 2 : d < 480 ? 5 : d < 1080 ? 15 : d < 2350 ? 35 : 70;
            positions.Add(center + d);
            positions.Add(center - d);
        }
        positions.Sort();
        return [..positions];
    }

    private ArrayMesh Patch(float[] xs, float[] zs)
    {
        var points = new Vector3[xs.Length * zs.Length];
        var normals = new Vector3[points.Length];
        var indices = new int[(xs.Length - 1) * (zs.Length - 1) * 6];
        int index = 0;
        for (int j = 0; j < zs.Length; j++)
        for (int i = 0; i < xs.Length; i++)
        {
            float x = xs[i], z = zs[j];
            int k = j * xs.Length + i;
            points[k] = new(x, Height(x, z), z);
            float r = Mathf.Clamp(.6f + new Vector2(x - 200, z - RoadZ).Length() * .0035f, .6f, 12f);
            normals[k] = new Vector3(Height(x - r, z) - Height(x + r, z), 2 * r,
                Height(x, z - r) - Height(x, z + r)).Normalized();
            if (i == 0 || j == 0) continue;
            indices[index++] = k - xs.Length - 1;
            indices[index++] = k - xs.Length;
            indices[index++] = k;
            indices[index++] = k - xs.Length - 1;
            indices[index++] = k;
            indices[index++] = k - 1;
        }
        return MeshFactory.Make(points, normals, indices);
    }
}

internal static class MeshFactory
{
    public static ArrayMesh Make(Vector3[] vertices, Vector3[] normals, int[] indices, Color[]? colors = null)
    {
        using var array = new Godot.Collections.Array();
        array.Resize((int)Mesh.ArrayType.Max);
        array[(int)Mesh.ArrayType.Vertex] = vertices;
        array[(int)Mesh.ArrayType.Normal] = normals;
        array[(int)Mesh.ArrayType.Index] = indices;
        if (colors != null) array[(int)Mesh.ArrayType.Color] = colors;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, array);
        return mesh;
    }
}
