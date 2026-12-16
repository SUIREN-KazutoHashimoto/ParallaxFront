using Godot;
using Parallax.Core.Fields;

namespace Parallax.Client;

/// <summary>Visual relief, in metres. The simulation always uses the edited integer grid.</summary>
internal sealed class Archipelago(FieldTerrain s)
{
    public const float Spacing = 16f, Vertical = 1.35f;
    public bool Night => s.Environment.Hour is < 6 or >= 19;
    public bool Raining => s.Environment.Weather == "rain";
    public float Sea => s.Map.SeaLevel * Vertical;
    public float Top { get; } = Math.Max(s.Map.SeaLevel, s.Map.Heights.Max()) * Vertical;
    public float Width => s.Map.Width * Spacing;
    public float Depth => s.Map.Depth * Spacing;
    public Vector3 At(Cell cell) => new(cell.X * Spacing, cell.Y * Vertical, cell.Z * Spacing);
    public ImageTexture Grain { get; } = NoiseMap();
    private readonly Relief relief = new(s.Map, s.Seed);
    public float Height(float x, float z) => relief.Height(x, z);
    internal float Height(float x, float z, out Vector2 slope) => relief.Height(x, z, out slope);

    private readonly List<ShaderMaterial> animated = [];
    private GroundCover? herbs;
    private TerrainFinish ground = null!, water = null!;
    private MultiMeshInstance3D? rainSheet;
    private DirectionalLight3D sun = null!;
    internal void AddWind(ShaderMaterial shader) => animated.Add(shader);

    public void UpdateDisplay(Vector3 eye, double elapsed, bool light)
    {
        foreach (var material in animated) material.SetShaderParameter("display_time", (float)elapsed);
        ground.Update(light, elapsed);
        water.Update(light, elapsed);
        herbs?.Update(eye, elapsed, light);
        if (sun.ShadowEnabled != (!light && !Raining)) sun.ShadowEnabled = !light && !Raining;
        if (rainSheet != null)
        {
            rainSheet.Visible = eye.Y >= Sea;
            rainSheet.Position = eye;
        }
    }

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
        ground = new(islands, Grain, Sea, rain: Raining);
        water = new(ocean, Grain, Sea, sea: true, rain: Raining);
        islands.SetShaderParameter("sea_level", Sea);
        ocean.SetShaderParameter("sea_level", Sea);
        relief.BindCoast(ocean, Sea, Width, Depth);
        Illuminate(parent, sky, islands, ocean);
        relief.Build(parent, ground, water, Sea);
        if (Raining) AddRain(parent);
        CoastSettlements.Build(parent, this, s, ground);
        Forest.PlantField(parent, this, s, ground);
        if (s.Map.Land.Contains(true))
            herbs = new GroundCover(parent, Height, (x, z, y) => y > Sea + .68f && x >= 0 && z >= 0 &&
                x < Width && z < Depth && !CoastSettlements.Cleared(this, x, z), s.Seed);
    }

    private void AddRain(Node3D parent)
    {
        // A moving box around the lens contains a fixed number of rain streaks.
        // The shader repeats the volume in WORLD coordinates, keeping each drop in place on a pause.
        var shader = new ShaderMaterial { Shader = GD.Load<Shader>("res://Rainfall.gdshader") };
        shader.SetShaderParameter("sea_level", Sea);
        shader.SetShaderParameter("night", Night);
        animated.Add(shader);
        const int count = 5500;
        var mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = new QuadMesh { Size = Vector2.One, Material = shader }, InstanceCount = count
        };
        var rolls = new Random(s.Seed ^ 0x5eed9);
        for (int i = 0; i < count; i++)
        {
            mesh.SetInstanceTransform(i, Transform3D.Identity);
            mesh.SetInstanceCustomData(i, new Color(rolls.NextSingle(), rolls.NextSingle(),
                rolls.NextSingle(), rolls.NextSingle()));
        }
        rainSheet = new()
        {
            Multimesh = mesh, CustomAabb = new Aabb(-Vector3.One * 16, Vector3.One * 32),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        parent.AddChild(rainSheet);
    }

    private void Illuminate(Node3D parent, ShaderMaterial sky, ShaderMaterial islands, ShaderMaterial ocean)
    {
        float angle = (s.Environment.Hour - 6) * Mathf.Tau / 24;
        float altitude = Mathf.Sin(angle);
        float light = Mathf.SmoothStep(-.16f, .32f, altitude);
        float lowSun = 1 - Mathf.SmoothStep(.03f, .57f, altitude);
        bool rain = Raining, haze = s.Environment.Weather == "haze";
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
        ocean.SetShaderParameter("sun_dir", direction);
        ocean.SetShaderParameter("temperate", s.Temperate);
        islands.SetShaderParameter("temperate", s.Temperate);
        float mist = rain ? .00155f : haze ? .00108f : s.Temperate ? .00072f : .00045f;
        var atmosphere = new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Sky,
                Sky = new Sky { SkyMaterial = sky, RadianceSize = Sky.RadianceSizeEnum.Size128 },
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color("809fd1").Lerp(new("d4e0ee"), light),
                AmbientLightEnergy = .30f + (s.Temperate ? .114f : .19f) * light + .04f * cloud,
                ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
                FogEnabled = true,
                FogLightColor = new Color("364865").Lerp(new Color("a8bed3")
                    .Lerp(new("ebb69a"), lowSun).Lerp(new("b3bdc5"), cloud), light),
                FogLightEnergy = .32f + .25f * light,
                FogSunScatter = .012f * (1 - cloud),
                FogDensity = mist,
                FogSkyAffect = .09f,
                TonemapMode = Godot.Environment.ToneMapper.Filmic,
                TonemapExposure = s.Temperate ? .94f : 1.09f
            }
        };
        // The mist layer has finite thickness. Looking down from high above it must not
        // obscure the field. Only the world environment changes, never the underwater copy.
        void ThinMist()
        {
            var eye = atmosphere.GetViewport().GetCamera3D();
            if (eye == null) return;
            float height = Math.Max(0, eye.GlobalPosition.Y - Sea);
            float column = height * mist / (.094f + cloud * .11f);
            float density = mist / Mathf.Sqrt(1 + column * column);
            if (Math.Abs(atmosphere.Environment.FogDensity - density) > .0000001f)
                atmosphere.Environment.FogDensity = density;
        }
        atmosphere.TreeEntered += () => RenderingServer.FramePreDraw += ThinMist;
        atmosphere.TreeExiting += () => RenderingServer.FramePreDraw -= ThinMist;
        parent.AddChild(atmosphere);
        sun = new DirectionalLight3D
        {
            LightColor = direct,
            LightEnergy = (.23f + .51f * light) * (1 - .69f * cloud),
            ShadowEnabled = !rain,
            DirectionalShadowMaxDistance = 255,
            DirectionalShadowFadeStart = .65f,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowSplit1 = s.Temperate ? .13f : .21f,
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
                Seed = seed ^ 7384, Frequency = .00062f, FractalOctaves = 3, FractalGain = .34f,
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
                float y;
                if (d > 200)
                {
                    // The horizon has progressively coarser triangles. Only the long wavelengths
                    // of a coastal shelf and folded ridgelines survive at that resolution.
                    float ridge = ridges.GetNoise2D(x, z);
                    float mass = shelf.GetNoise2D(x * .032f, z * .032f);
                    float foothills = shelf.GetNoise2D(x * .092f, z * .092f);
                    float summit = Mathf.SmoothStep(-.18f, .85f, .11f + .39f * ridge + .63f * mass);
                    float fold = Mathf.SmoothStep(0, .75f, ridge) * 12 + 16 * foothills;
                    y = sea - 15 + Mathf.SmoothStep(200, 1310, d) * summit * (155 + fold);
                }
                else
                {
                    y = Interpolate(map, u, v, shelf);
                    if (d > Spacing * .5f)
                    {
                        float noise = shelf.GetNoise2D(x, z);
                        float offshore = Mathf.SmoothStep(8, 115 + 76 * noise, d);
                        float floor = sea - 15 + noise * 12 * (1 - Mathf.SmoothStep(96, 200, d));
                        y = Mathf.Lerp(y, floor, offshore)
                            + 6 * noise * Mathf.SmoothStep(8, 40, d) * (1 - offshore);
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
                float radius = fine ? 3.6f : 4.45f;
                axis.Add(center - radius);
                axis.Add(center);
                axis.Add(center + radius);
                if (fine && i + 1 < count) axis.Add(center + 8);
            }
            axis.Add(end + 8);
            for (float d = 8; d < 5500;)
            {
                d += d < 88 ? 8 : d < 344 ? 20 : d < 1480 ? 43 : d < 2800 ? 92 : 225;
                axis.Add(-d);
                axis.Add(end + d);
            }
            axis.Sort();
            return [.. axis];
        }

        private static float Interpolate(FieldMap map, float x, float z, FastNoiseLite shelf)
        {
            int i = Mathf.RoundToInt(x / Spacing), j = Mathf.RoundToInt(z / Spacing);
            var offset = new Vector2(x - i * Spacing, z - j * Spacing);
            float centre = Vertical * map.Heights[j * map.Width + i];
            if (offset == Vector2.Zero) return centre;

            // Blend a circular neighbourhood instead of stretching a flat patch along each
            // grid axis. The compact kernel reaches zero before a fourth row can contribute.
            float wx = offset.X + 3.7f * shelf.GetNoise2D(x * 1.72f, z * 1.72f);
            float wz = offset.Y + 3.7f * shelf.GetNoise2D(x * 1.72f + 318, z * 1.72f);
            float total = 0, elevation = 0;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (!FieldDomain.InBounds(map, i + dx, j + dz)) continue;
                float u = wx - dx * Spacing, v = wz - dz * Spacing;
                float falloff = 1 - (u * u + v * v) / 400;
                if (falloff <= 0) continue;
                float weight = falloff * falloff * falloff;
                total += weight;
                elevation += weight * map.Heights[(j + dz) * map.Width + i + dx];
            }
            float bed = Vertical * elevation / total + .74f * shelf.GetNoise2D(x * 3.5f, z * 3.5f);
            float distance = offset.Length();
            // Keep the contact area beneath each vehicle, particularly near a sheer bank.
            float blend = Mathf.SmoothStep(2.3f, 8, distance);
            float rise = .2f + 11 * Mathf.SmoothStep(3.5f, 8, distance) + 172 * Mathf.SmoothStep(6, 8, distance);
            float y = centre + Mathf.Clamp((bed - centre) * blend, -rise, rise);
            // Keep links between two adjacent stops on the same side of the waterline.
            if (offset.X == 0 || offset.Y == 0)
            {
                int next = (j + Math.Sign(offset.Y)) * map.Width + i + Math.Sign(offset.X);
                float other = map.Heights[next] * Vertical;
                float sea = map.SeaLevel * Vertical;
                if (Math.Min(centre, other) > sea) y = Math.Max(y, sea + .34f);
                if (Math.Max(centre, other) < sea) y = Math.Min(y, sea - Vertical);
            }
            return y;
        }

        private static int Segment(float[] axis, float x)
        {
            int index = Array.BinarySearch(axis, x);
            return Math.Clamp(index < 0 ? ~index - 1 : index, 0, axis.Length - 2);
        }

        // Match the diagonal used by the mesh, including the non-uniform horizon grid.
        public float Height(float x, float z) => Height(x, z, out _);

        public float Height(float x, float z, out Vector2 slope)
        {
            int i = Segment(xs, x), j = Segment(zs, z);
            float dx = xs[i + 1] - xs[i], dz = zs[j + 1] - zs[j];
            float u = Mathf.Clamp((x - xs[i]) / dx, 0, 1);
            float v = Mathf.Clamp((z - zs[j]) / dz, 0, 1);
            float start = heights[i, j], end = heights[i + 1, j + 1];
            float middle = u > v ? heights[i + 1, j] : heights[i, j + 1];
            slope = u > v ? new((middle - start) / dx, (end - middle) / dz)
                : new((end - middle) / dx, (middle - start) / dz);
            return start * (1 - Math.Max(u, v)) + middle * Math.Abs(u - v) + end * Math.Min(u, v);
        }

        // A regular four-metre sample of the rendered relief, including the shelf offshore.
        // It is static for the life of this map, so water never needs a second camera or
        // access to any vehicles, even those outside the observer's current perspective.
        public void BindCoast(ShaderMaterial ocean, float sea, float width, float depth)
        {
            const int pitch = 4, margin = 128;
            int w = ((int)width + 2 * margin) / pitch + 1, h = ((int)depth + 2 * margin) / pitch + 1;
            var samples = new byte[w * h * sizeof(float)];
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                float height = Height(x * pitch - margin, z * pitch - margin) - sea;
                BitConverter.TryWriteBytes(samples.AsSpan((z * w + x) * sizeof(float)), height);
            }
            using var image = Image.CreateFromData(w, h, false, Image.Format.Rf, samples);
            ocean.SetShaderParameter("coast", ImageTexture.CreateFromImage(image));
            ocean.SetShaderParameter("coast_uv", new Vector3(1f / (pitch * w), 1f / (pitch * h), margin + pitch * .5f));
        }

        public void Build(Node3D parent, TerrainFinish islands, TerrainFinish ocean, float sea)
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
                islands.Mount(parent, new MeshInstance3D { Mesh = mesh });
                if (!wet) continue;
                // Reuse the same triangles. The sea shader flattens them and retains the exact local depth.
                ocean.Mount(parent, new MeshInstance3D
                {
                    Mesh = mesh,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    CustomAabb = new Aabb(new(xs[i], sea - .1f, zs[j]),
                        new(xs[i + w - 1] - xs[i], .2f, zs[j + h - 1] - zs[j]))
                });
            }
        }
    }
}
