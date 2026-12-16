using Godot;
using Parallax.Core.Fields;

namespace Parallax.Client;

/// <summary>Visual relief, in metres. The simulation always uses the edited integer grid.</summary>
internal sealed class Archipelago(FieldScenario s)
{
    public const float Spacing = 16f, Vertical = 1.35f;
    public float Sea => s.Map.SeaLevel * Vertical;
    public float Width => s.Map.Width * Spacing;
    public float Depth => s.Map.Depth * Spacing;
    public Vector3 At(Cell cell) => new(cell.X * Spacing, cell.Y * Vertical, cell.Z * Spacing);
    public ImageTexture Grain { get; } = NoiseMap();
    private readonly Relief relief = new(s.Map, s.Generation.Seed);
    public float Height(float x, float z) => relief.Height(x, z);

    public void Build(Node3D parent)
    {
        ShaderMaterial Material(string file)
        {
            var shader = new ShaderMaterial { Shader = GD.Load<Shader>($"res://Archipelago{file}.gdshader") };
            shader.SetShaderParameter("grain", Grain);
            return shader;
        }

        var islands = Material("Ground");
        var ocean = Material("Sea");
        var sky = Material("Sky");
        islands.SetShaderParameter("sea_level", Sea);
        ocean.SetShaderParameter("sea_level", Sea);
        Illuminate(parent, sky, islands, ocean);
        relief.Build(parent, islands, ocean, Sea);
        Forest.PlantField(parent, this, s);
    }

    private void Illuminate(Node3D parent, ShaderMaterial sky, ShaderMaterial islands, ShaderMaterial ocean)
    {
        float angle = (s.Environment.Hour - 6) * Mathf.Tau / 24;
        float altitude = Mathf.Sin(angle);
        float light = Mathf.SmoothStep(-.16f, .32f, altitude);
        float lowSun = 1 - Mathf.SmoothStep(.03f, .57f, altitude);
        bool rain = s.Environment.Weather == "rain", haze = s.Environment.Weather == "haze";
        float cloud = rain ? 1 : haze ? .41f : 0;
        // A cool fill from the moon keeps night scenes navigable.
        Vector3 direction = new Vector3(-Mathf.Cos(angle), .79f * altitude, .54f).Normalized();
        var key = altitude < 0 ? -direction : direction;
        key.Y = Math.Max(.13f, key.Y);
        var tint = new Color("fff3e1").Lerp(new("ffac72"), lowSun).Lerp(new("e1eafa"), cloud);
        var direct = new Color("a9c7fc").Lerp(tint, light);
        sky.SetShaderParameter("sun_dir", direction);
        sky.SetShaderParameter("daylight", light);
        sky.SetShaderParameter("cloud_cover", cloud);
        islands.SetShaderParameter("rain", rain ? 1f : 0f);
        ocean.SetShaderParameter("wind", rain ? 1f : haze ? .19f : .33f);
        ocean.SetShaderParameter("daylight", light);
        parent.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Sky,
                Sky = new Sky { SkyMaterial = sky, RadianceSize = Sky.RadianceSizeEnum.Size128 },
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color("809fd1").Lerp(new("c7d6e5"), light),
                AmbientLightEnergy = .29f + .10f * light + .08f * cloud,
                ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
                FogEnabled = true,
                FogLightColor = new Color("364865").Lerp(new Color("a8bed3")
                    .Lerp(new("ebb69a"), lowSun).Lerp(new("b3bdc5"), cloud), light),
                FogLightEnergy = .32f + .25f * light,
                FogSunScatter = .012f * (1 - cloud),
                FogDensity = rain ? .00155f : haze ? .00108f : .00041f,
                FogSkyAffect = .09f,
                TonemapMode = Godot.Environment.ToneMapper.Filmic,
                TonemapExposure = 1.09f
            }
        });
        var sun = new DirectionalLight3D
        {
            LightColor = direct,
            LightEnergy = (.23f + .51f * light) * (1 - .69f * cloud),
            ShadowEnabled = !rain,
            DirectionalShadowMaxDistance = 220,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowSplit1 = .21f,
            DirectionalShadowBlendSplits = true,
            ShadowBias = .065f, ShadowNormalBias = 1.1f
        };
        parent.AddChild(sun);
        sun.Basis = Basis.LookingAt(-key.Normalized(), Vector3.Up);
    }

    private static ImageTexture NoiseMap()
    {
        using var source = new FastNoiseLite
        {
            Seed = 207, Frequency = .018f, FractalOctaves = 7, FractalGain = .60f,
            NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth
        };
        using var image = source.GetSeamlessImage(512, 512, false, false, .25f);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    private sealed class Relief
    {
        private readonly float[] xs, zs;
        private readonly float[,] heights;

        public Relief(FieldMap map, int seed)
        {
            bool fine = map.Width * map.Depth <= 4096;
            xs = Axis(map.Width, fine);
            zs = Axis(map.Depth, fine);
            heights = new float[xs.Length, zs.Length];
            using var shelf = new FastNoiseLite { Seed = seed, Frequency = .015f, FractalOctaves = 3 };
            using var ridges = new FastNoiseLite
            {
                Seed = seed ^ 7384, Frequency = .00093f, FractalOctaves = 5, FractalGain = .47f,
                FractalType = FastNoiseLite.FractalTypeEnum.Ridged
            };
            float sea = map.SeaLevel * Vertical;
            float lastX = (map.Width - 1) * Spacing, lastZ = (map.Depth - 1) * Spacing;
            for (int i = 0; i < xs.Length; i++)
            for (int j = 0; j < zs.Length; j++)
            {
                float x = xs[i], z = zs[j];
                float u = Math.Clamp(x, 0, lastX), v = Math.Clamp(z, 0, lastZ);
                float d = 8 + new Vector2(Math.Max(0, Math.Abs(x - u) - 8), Math.Max(0, Math.Abs(z - v) - 8)).Length();
                float y = Interpolate(map, u, v, shelf);
                if (d > Spacing * .5f)
                {
                    // Extend the outer half-cells unchanged. Break up the islands beyond them.
                    float noise = shelf.GetNoise2D(x, z);
                    float offshore = Mathf.SmoothStep(8, 115 + 76 * noise, d);
                    y = Mathf.Lerp(y, sea - 15 + noise * 12, offshore)
                        + 6 * noise * Mathf.SmoothStep(8, 40, d) * (1 - offshore);
                    if (d > 230)
                    {
                        float ridge = ridges.GetNoise2D(x, z);
                        float coast = shelf.GetNoise2D(x * .045f, z * .045f);
                        float summit = Math.Max(0, .02f + .62f * ridge + coast);
                        y += Mathf.SmoothStep(230, 1290, d) * summit * (285 + 35 * noise);
                    }
                }
                heights[i, j] = y;
            }
        }

        private static float[] Axis(int count, bool fine)
        {
            float end = (count - 1) * Spacing;
            List<float> axis = [-8];
            for (int i = 0; i < count; i++)
            {
                float center = i * Spacing;
                axis.Add(center - 3);
                axis.Add(center);
                axis.Add(center + 3);
                if (fine && i + 1 < count) axis.Add(center + 8);
            }
            axis.Add(end + 8);
            for (float d = 8; d < 5500;)
            {
                d += d < 88 ? 8 : d < 344 ? 20 : d < 1480 ? 53 : d < 2800 ? 105 : 260;
                axis.Add(-d);
                axis.Add(end + d);
            }
            axis.Sort();
            return [.. axis];
        }

        private static float Interpolate(FieldMap map, float x, float z, FastNoiseLite shelf)
        {
            int i = Math.Min((int)(x / Spacing), map.Width - 2);
            int j = Math.Min((int)(z / Spacing), map.Depth - 2);
            int k = j * map.Width + i, l = k + map.Width;
            // Leave a level footprint for the vehicle at every stop, including steep coastlines.
            float u = Mathf.SmoothStep(3, Spacing - 3, x - i * Spacing);
            float v = Mathf.SmoothStep(3, Spacing - 3, z - j * Spacing);
            // Meander the contour between stops without altering any cell centre or overshooting.
            if (u is > 0 and < 1) u += u * (1 - u) * shelf.GetNoise2D(x * 2, z * 2);
            if (v is > 0 and < 1) v += v * (1 - v) * shelf.GetNoise2D(x * 2 + 318, z * 2);
            var h = map.Heights;
            return Vertical * Mathf.Lerp(Mathf.Lerp(h[k], h[k + 1], u), Mathf.Lerp(h[l], h[l + 1], u), v);
        }

        private static int Segment(float[] axis, float x)
        {
            int index = Array.BinarySearch(axis, x);
            return Math.Clamp(index < 0 ? ~index - 1 : index, 0, axis.Length - 2);
        }

        // Match the diagonal used by the mesh, including the non-uniform horizon grid.
        public float Height(float x, float z)
        {
            int i = Segment(xs, x), j = Segment(zs, z);
            float u = Mathf.Clamp((x - xs[i]) / (xs[i + 1] - xs[i]), 0, 1);
            float v = Mathf.Clamp((z - zs[j]) / (zs[j + 1] - zs[j]), 0, 1);
            return (1 - Math.Max(u, v)) * heights[i, j] + Math.Min(u, v) * heights[i + 1, j + 1]
                + (u > v ? (u - v) * heights[i + 1, j] : (v - u) * heights[i, j + 1]);
        }

        public void Build(Node3D parent, Material islands, Material ocean, float sea)
        {
            const int span = 56;
            for (int i = 0; i < xs.Length - 1; i += span)
            for (int j = 0; j < zs.Length - 1; j += span)
            {
                int w = Math.Min(span + 1, xs.Length - i), h = Math.Min(span + 1, zs.Length - j);
                var points = new Vector3[w * h];
                var normals = new Vector3[points.Length];
                var indices = new int[(w - 1) * (h - 1) * 6];
                int cursor = 0;
                bool wet = false;
                for (int z = j; z < j + h; z++)
                for (int x = i; x < i + w; x++)
                {
                    int k = (z - j) * w + x - i;
                    wet |= heights[x, z] < sea;
                    points[k] = new(xs[x], heights[x, z], zs[z]);
                    int a = Math.Max(0, x - 1), b = Math.Min(xs.Length - 1, x + 1);
                    int c = Math.Max(0, z - 1), d = Math.Min(zs.Length - 1, z + 1);
                    normals[k] = new Vector3((heights[a, z] - heights[b, z]) / (xs[b] - xs[a]), 1,
                        (heights[x, c] - heights[x, d]) / (zs[d] - zs[c])).Normalized();
                    if (x == i || z == j) continue;
                    indices[cursor++] = k - w - 1;
                    indices[cursor++] = k - w;
                    indices[cursor++] = k;
                    indices[cursor++] = k - w - 1;
                    indices[cursor++] = k;
                    indices[cursor++] = k - 1;
                }
                var mesh = MeshFactory.Make(points, normals, indices);
                parent.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = islands });
                if (!wet) continue;
                // Reuse the same triangles. The sea shader flattens them and retains the exact local depth.
                parent.AddChild(new MeshInstance3D
                {
                    Mesh = mesh, MaterialOverride = ocean,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    CustomAabb = new Aabb(new(xs[i], sea - .1f, zs[j]),
                        new(xs[i + w - 1] - xs[i], .2f, zs[j + h - 1] - zs[j]))
                });
            }
        }
    }
}
