using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

/// <summary>One static surface shared by the camera, pose renderer and terrain mesh. The
/// operations map consists of 256 × 256 cells. Outside it the mesh opens into a coarse skyline.</summary>
internal sealed class OpLandscape
{
    private const int Edge = 256, Pitch = 16, Coast = 2560;
    private static readonly float[,] Surface = Bake();
    private readonly ShaderMaterial water, ground;
    private readonly WorldEnvironment sky;
    private readonly GroundCover grass;
    private readonly Node3D gantry = new() { Name = "TideStation" };
    private readonly Node3D wreck = new() { Name = "FallenSpan", Visible = false };
    private readonly List<ShaderMaterial> wind = [];

    private static float[,] Bake()
    {
        var a = new float[Edge + 1, Edge + 1];
        using var noise = new FastNoiseLite
        {
            Seed = 153, Frequency = .0021f, FractalOctaves = 4, FractalGain = .43f,
            NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth
        };
        for (int i = 0; i <= Edge; i++)
        for (int j = 0; j <= Edge; j++)
        {
            int x = i * Pitch, z = j * Pitch;
            float hills = noise.GetNoise2D(x, z);
            float rim = Mathf.SmoothStep(0, 760, Math.Max(1660 - z, Math.Abs(x - 2048) - 1344));
            float plain = 13f + 10f * hills + 2.5f * Mathf.Sin(z * .014f + .002f * x);
            // An almost level concrete apron for the gantry and the coast road to either side.
            float dist = new Vector2(x - 2048, z - 2048).Length();
            plain = Mathf.Lerp(14, plain, Mathf.SmoothStep(51, 220, dist));
            float ridge = 17f + 48f * (1 - Mathf.Abs(noise.GetNoise2D(x * .82f, z * .82f)));
            float inland = plain + ridge * rim;
            float beach = Mathf.Clamp((Coast - z) * (.072f + .032f * hills), -38, 9);
            a[i, j] = Mathf.Lerp(beach, inland, Mathf.SmoothStep(56, 222, Coast - z));
        }
        return a;
    }

    public static float Height(float x, float z)
    {
        if (z >= Coast) return 0;
        float fx = Math.Clamp(x / Pitch, 0, Edge), fz = Math.Clamp(z / Pitch, 0, Edge);
        int i = Math.Min((int)fx, Edge - 1), j = Math.Min((int)fz, Edge - 1);
        float u = fx - i, v = fz - j;
        // The SW-to-NE diagonal is the same diagonal used by Tile.
        float corner = u > v ? Surface[i + 1, j] : Surface[i, j + 1];
        return Surface[i, j] * (1 - Math.Max(u, v)) + corner * Math.Abs(u - v) + Surface[i + 1, j + 1] * Math.Min(u, v);
    }

    public OpLandscape(Node3D world)
    {
        using var noise = new FastNoiseLite
        {
            Seed = 466, Frequency = .021f, FractalOctaves = 7, FractalGain = .59f,
            NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth
        };
        using var image = noise.GetSeamlessImage(512, 512, false, false, .25f);
        image.GenerateMipmaps();
        var grain = ImageTexture.CreateFromImage(image);

        ShaderMaterial Finish(string file)
        {
            var material = new ShaderMaterial { Shader = GD.Load<Shader>($"res://{file}.gdshader") };
            material.SetShaderParameter("grain", grain);
            return material;
        }

        var sun = new Vector3(-.64f, .70f, .43f).Normalized();
        var clouds = Finish("ArchipelagoSky");
        clouds.SetShaderParameter("sun_dir", sun);
        clouds.SetShaderParameter("daylight", 1f);
        clouds.SetShaderParameter("cloud_cover", .07f);
        sky = new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Sky,
                Sky = new Sky { SkyMaterial = clouds, RadianceSize = Sky.RadianceSizeEnum.Size128 },
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color("dbe8f4"), AmbientLightEnergy = .432f,
                ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
                FogEnabled = true, FogLightColor = new Color("b3c7d4"),
                FogLightEnergy = .505f, FogSunScatter = .019f, FogDensity = .000427f, FogSkyAffect = .07f,
                TonemapMode = Godot.Environment.ToneMapper.Filmic, TonemapExposure = .964f
            }
        };
        world.AddChild(sky);
        world.AddChild(new DirectionalLight3D
        {
            Basis = Basis.LookingAt(-sun, Vector3.Up), LightColor = new Color("ffe8ca"), LightEnergy = .74f,
            ShadowEnabled = true, DirectionalShadowMaxDistance = 118,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowSplit1 = .203f, DirectionalShadowFadeStart = .71f,
            ShadowBias = .062f, ShadowNormalBias = 1.07f
        });

        ground = Finish("OpLandscapeGround");
        ground.SetShaderParameter("loam", SoilDetail.Get());
        water = Finish("ArchipelagoSea");
        water.SetShaderParameter("daylight", 1f);
        water.SetShaderParameter("wind", .33f);
        water.SetShaderParameter("sun_dir", sun);
        water.SetShaderParameter("temperate", true);
        using var coast = Image.CreateEmpty(Edge + 1, Edge + 1, false, Image.Format.Rf);
        for (int x = 0; x <= Edge; x++)
        for (int z = 0; z <= Edge; z++) coast.SetPixel(x, z, new Color(Surface[x, z], 0, 0));
        water.SetShaderParameter("coast", ImageTexture.CreateFromImage(coast));
        float inv = 1f / (Pitch * (Edge + 1));
        water.SetShaderParameter("coast_uv", new Vector3(inv, inv, Pitch * .5f));
        Build(world);
        var shade = Forest.OperationGrove(world, wind);
        ground.SetShaderParameter("shade", shade);
        world.AddChild(gantry);
        world.AddChild(wreck);
        CoastSettlements.OperationPorts(world, gantry, wreck, grain);
        grass = new GroundCover(world, Height, Meadow, 734);
    }

    private static bool Meadow(float x, float z, float height)
    {
        if (height < 1.65f || Math.Abs(z - 2048) < 5.2f) return false;
        if (Math.Abs(x - 2048) < 19 && Math.Abs(z - 2048) < 27) return false;
        float trail = 1610f + 30 * MathF.Sin(x * .004f) + 17 * MathF.Sin(x * .011f);
        return Math.Abs(z - trail) > 2.7f && Math.Abs(z - trail - 770) > 2.7f;
    }

    public void Update(Vector3 eye, double time, OpView view)
    {
        float column = Math.Max(0, eye.Y) / 310;
        sky.Environment.FogDensity = .000427f / MathF.Sqrt(1 + column * column);
        water.SetShaderParameter("display_time", (float)time);
        foreach (var shader in wind) shader.SetShaderParameter("display_time", (float)time);
        grass.Update(eye, time, eye.Z > Coast + 20);
        bool fallen = view.Demolished;
        if (wreck.Visible == fallen) return;
        wreck.Visible = fallen;
        gantry.Visible = !fallen;
        ground.SetShaderParameter("demolished", fallen);
    }

    private void Build(Node3D parent)
    {
        const int border = 40, n = Edge + 1 + 2 * border;
        var axis = new float[n];
        for (int i = 0; i <= Edge; i++) axis[border + i] = i * Pitch;
        for (int i = 1; i <= border; i++)
        {
            float reach = i * (Pitch + .144f * i * i);
            axis[border - i] = -reach;
            axis[border + Edge + i] = Pitch * Edge + reach;
        }
        var height = new float[n, n];
        using var noise = new FastNoiseLite
        {
            Seed = 9183, Frequency = .00072f, FractalOctaves = 4,
            FractalType = FastNoiseLite.FractalTypeEnum.Ridged
        };
        for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++)
        {
            int a = Math.Clamp(i - border, 0, Edge), b = Math.Clamp(j - border, 0, Edge);
            float local = Surface[a, b];
            if (i == a + border && j == b + border)
            {
                height[i, j] = local;
                continue;
            }
            float x = axis[i], z = axis[j];
            float range = new Vector2(x - a * Pitch, z - b * Pitch).Length();
            float ridge = noise.GetNoise2D(x, z);
            float slope = Mathf.SmoothStep(0, 530, range);
            float offshore = Mathf.SmoothStep(2090, 3900, z);
            float mountain = 59 + 82 * ridge + Mathf.SmoothStep(550, 1900, range) * (194 + 113 * ridge);
            height[i, j] = Mathf.Lerp(local, mountain - offshore * 312, slope);
        }
        const int span = 48;
        for (int i = 0; i < n - 1; i += span)
        for (int j = 0; j < n - 1; j += span) Tile(i, j);

        void Tile(int l, int t)
        {
            int w = Math.Min(span + 1, n - l), h = Math.Min(span + 1, n - t);
            var positions = new Vector3[w * h];
            var normals = new Vector3[w * h];
            var triangles = new int[(w - 1) * (h - 1) * 6];
            int next = 0;
            bool wet = false;
            for (int j = t; j < t + h; j++)
            for (int i = l; i < l + w; i++)
            {
                int k = (j - t) * w + i - l;
                positions[k] = new(axis[i], height[i, j], axis[j]);
                wet |= height[i, j] < 0;
                int left = Math.Max(0, i - 1), right = Math.Min(n - 1, i + 1);
                int up = Math.Max(0, j - 1), down = Math.Min(n - 1, j + 1);
                normals[k] = new Vector3(
                    (height[left, j] - height[right, j]) / (axis[right] - axis[left]), 1,
                    (height[i, up] - height[i, down]) / (axis[down] - axis[up])).Normalized();
                if (i == l || j == t) continue;
                triangles[next++] = k - w - 1; triangles[next++] = k - w; triangles[next++] = k;
                triangles[next++] = k - w - 1; triangles[next++] = k; triangles[next++] = k - 1;
            }
            var mesh = MeshFactory.Make(positions, normals, triangles);
            parent.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = ground,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            if (!wet) return;
            parent.AddChild(new MeshInstance3D
            {
                Mesh = mesh, MaterialOverride = water, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = new Aabb(new(axis[l], -.2f, axis[t]), new(axis[l + w - 1] - axis[l], .4f, axis[t + h - 1] - axis[t]))
            });
        }
    }
}
