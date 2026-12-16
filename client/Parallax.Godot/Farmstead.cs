using Godot;

namespace Parallax.Client;

/// <summary>Roadside scenery. Coordinates below are in metres relative to the road centreline.</summary>
internal static class Farmstead
{
    private static readonly Vector3 X = Vector3.Right, Y = Vector3.Up, Z = Vector3.Back;
    private static readonly Color Timber = new("68523e"), Iron = new("343633"), Lime = new("c5b9a0");
    private enum Finish { Plain, Wood, Stone, Tile, Crop, Brick, Board }

    public static bool Cultivated(float x, float dz) =>
        x is >= 49 and <= 124 && dz is > 9 and < 36 ||
        x is >= 169 and <= 267 && dz is > 10 and < 60 ||
        x is >= 297 and <= 361 && dz is > 12 and < 57;

    public static Node3D Create(Landscape world)
    {
        var site = new Site(world);
        site.Fence(-6, 31);
        site.Fence(42, 96);
        site.Fence(119, 145);
        site.Wall(1, 19);
        site.Wall(23, 44);
        site.Wall(49, 70);
        site.Flush("Pasture");
        site.Lines();
        site.Flush("Poles");

        site.House(61, 17, 12.6f, 8.1f, 5.55f, -.13f, new("874634"), false);
        site.House(85, 20, 15.6f, 9, 4.65f, 1.46f, new("544d43"), true);
        site.House(102, 30, 8, 5.3f, 3.3f, -.29f, new("784734"), true);
        site.House(116, 17, 10.4f, 7.3f, 3.55f, .14f, new("504f4e"), false);
        site.Wall(78, 103);
        site.Wall(108, 126);
        site.Flush("Homesteads");

        site.Fence(192, 222);
        site.Fence(282, 316);
        site.Field(172, 218, 14, 58, new("988044"), .16f);
        site.Field(220, 264, 12, 50, new("526339"), -.10f);
        site.Field(300, 358, 16, 54, new("8a683f"), .30f);
        site.Flush("Crops");
        return site.Root;
    }

    private sealed class Site(Landscape world)
    {
        public readonly Node3D Root = new() { Name = "Farmstead" };
        private readonly Random random = new(78281);
        private readonly List<Vector3> positions = [], normals = [];
        private readonly List<Color> colors = [];
        private readonly List<Vector2> coords = [];
        private readonly ShaderMaterial material = new() { Shader = new Shader { Code = Surface } };
        private float Pick(float min, float max) => Mathf.Lerp(min, max, random.NextSingle());
        private Color Weather(Color color) => color.Darkened(Pick(0, .22f));

        private Vector3 Ground(float x, float z) => new(x, world.Height(x, z + world.RoadZ), z + world.RoadZ);

        public void Flush(string name)
        {
            using var data = new Godot.Collections.Array();
            data.Resize((int)Mesh.ArrayType.Max);
            data[(int)Mesh.ArrayType.Vertex] = positions.ToArray();
            data[(int)Mesh.ArrayType.Normal] = normals.ToArray();
            data[(int)Mesh.ArrayType.Color] = colors.ToArray();
            data[(int)Mesh.ArrayType.TexUV] = coords.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, data);
            Root.AddChild(new MeshInstance3D
            {
                Name = name, Mesh = mesh, MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            });
            positions.Clear(); normals.Clear(); coords.Clear(); colors.Clear();
        }

        private void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 outside, Color color, Finish finish,
            Vector3 u, Vector3 v)
        {
            var n = (c - a).Cross(b - a).Normalized();
            if (n.Dot(outside) < 0) { (b, c) = (c, b); n = -n; }
            color.A = (int)finish / 8f;
            void Add(Vector3 p)
            {
                positions.Add(p);
                normals.Add(n);
                colors.Add(color);
                coords.Add(new(p.Dot(u), p.Dot(v)));
            }
            Add(a); Add(b); Add(c);
        }

        private void Panel(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outside, Color color, Finish finish)
        {
            var u = b - a;
            var v = d - a;
            if (finish == Finish.Wood && v.LengthSquared() > u.LengthSquared()) (u, v) = (v, u);
            u = u.Normalized(); v = v.Normalized();
            Face(a, b, c, outside, color, finish, u, v);
            Face(a, c, d, outside, color, finish, u, v);
        }

        // Half-extents need not be orthogonal, allowing rails to follow the ground and posts to lean.
        private void Block(Vector3 p, Vector3 x, Vector3 y, Vector3 z, Color color, Finish finish = Finish.Plain)
        {
            void Pair(Vector3 normal, Vector3 u, Vector3 v)
            {
                void Side(Vector3 axis)
                {
                    var q = p + axis;
                    Panel(q - u - v, q + u - v, q + u + v, q - u + v, axis, color, finish);
                }
                Side(normal); Side(-normal);
            }
            Pair(x, z, y); Pair(y, x, z); Pair(z, x, y);
        }

        private void FencePost(Vector3 a, Vector3 b, float thickness, Color color)
        {
            float angle = Pick(-.15f, .15f);
            Block((a + b) / 2, X.Rotated(Y, angle) * thickness, (b - a) / 2,
                Z.Rotated(Y, angle) * thickness, color, Finish.Wood);
        }

        public void Fence(float start, float end)
        {
            Vector3 previous = default;
            int span = 0;
            for (float x = start; x <= end; x += Pick(2.45f, 3.17f), span++)
            {
                var basePoint = Ground(x, -5.72f + .28f * Mathf.Sin(.21f * x) + Pick(-.08f, .08f));
                var head = basePoint + new Vector3(Pick(-.11f, .11f), Pick(1.14f, 1.34f), Pick(-.08f, .08f));
                FencePost(basePoint - Y * .26f, head, Pick(.072f, .098f), Weather(Timber));
                if (span > 0)
                {
                    void Rail(Vector3 a, Vector3 b)
                    {
                        Block((a + b) / 2 + .106f * Z, (b - a) / 2, Y * .067f, Z * .031f,
                            Weather(new("897254")), Finish.Wood);
                    }
                    Rail(previous - .67f * Y, head - .67f * Y);
                    if (span % 13 == 7) Rail(previous - .23f * Y, head - 1.04f * Y);
                    else Rail(previous - .23f * Y, head - .23f * Y);
                    if (span % 9 == 5) Rail(previous - .94f * Y, head - .28f * Y);
                }
                if (x < 29)
                    foreach (float offset in new[] { .23f, .67f })
                        Block(head - Y * offset + Z * .141f, .014f * X, .014f * Y, .008f * Z, Iron);
                previous = head;
            }
        }

        public void Wall(float start, float end)
        {
            for (int row = 0; row < 4; row++)
            {
                float x = start + (row % 2) * .27f;
                while (x < end)
                {
                    float next = x + Pick(.44f, .94f);
                    float z = 7.3f + .32f * Mathf.Cos(x * .23f);
                    var a = Ground(x, z);
                    var b = Ground(next, z);
                    float rise = .70f + .15f * Mathf.Sin(x * .68f) + .19f * Mathf.Sin(x * .31f);
                    if (row * .205f < rise && (row < 3 || random.NextSingle() < .72f))
                    {
                        var p = (a + b) / 2 + Y * (.206f * row + .008f) + Z * Pick(-.045f, .045f);
                        var along = (b - a) * .5f + Y * Pick(-.03f, .03f);
                        var across = Z * Pick(.235f, .33f) + X * Pick(-.064f, .064f);
                        var color = new Color("57544b").Lerp(new("918674"), random.NextSingle());
                        Block(p, along, Y * Pick(.098f, .127f), across, color, Finish.Stone);
                    }
                    x = next;
                }
            }
        }

        public void Lines()
        {
            Vector3 previous = default;
            foreach (int x in new[] { 4, 46, 91, 135, 183, 229 })
            {
                var foot = Ground(x, -7.35f + Pick(-.25f, .25f));
                var top = foot + new Vector3(Pick(-.12f, .12f), 7.75f, Pick(-.09f, .09f));
                var wood = Weather(new("624937"));
                FencePost(foot - Y * .42f, top + Y * .41f, .109f, wood);
                Block(top, .09f * X, .09f * Y, 1.21f * Z, wood, Finish.Wood);
                foreach (int side in new[] { -1, 1 })
                {
                    Vector3 beam = (Y + Z * side) * .36f;
                    Block(top - .4f * Y + .109f * X + Z * .36f * side, .026f * X,
                        beam, (Z - Y * side) * .024f, Iron);
                    var pin = Z * (side * 1.03f) + Y * .28f;
                    Block(top + pin - Y * .105f, .035f * X, .111f * Y, .035f * Z, Iron);
                    Block(top + pin, .068f * X, .071f * Y, .068f * Z, new("748682"));
                    if (previous == default) continue;
                    var from = previous + pin;
                    for (int k = 1; k <= 16; k++)
                    {
                        float t = k / 16f;
                        var to = previous.Lerp(top, t) + pin - Y * (4.2f * t * (1 - t));
                        Block((from + to) / 2, (to - from) / 2, .017f * Y, .017f * Z, Iron);
                        from = to;
                    }
                }
                previous = top;
            }
        }

        public void Field(int left, int right, int start, int end, Color crop, float angle)
        {
            var u = X.Rotated(Y, angle);
            var v = Z.Rotated(Y, angle);
            for (int x = left; x < right; x += 2)
            for (int z = start; z < end; z += 2)
            {
                // Follow the same diagonal as the terrain to avoid exposed triangles on the hillside.
                var a = Ground(x, z) + .052f * Y;
                var b = Ground(x + 2, z) + .052f * Y;
                var c = Ground(x + 2, z + 2) + .052f * Y;
                var d = Ground(x, z + 2) + .052f * Y;
                var shade = crop.Darkened(.045f + .04f * Mathf.Sin(.11f * x + .42f * z));
                Face(a, b, c, Y, shade, Finish.Crop, u, v);
                Face(a, c, d, Y, shade, Finish.Crop, u, v);
            }
        }

        public void House(float x, float z, float length, float width, float eaves, float angle, Color roof, bool barn)
        {
            var u = X.Rotated(Y, angle);
            var v = Z.Rotated(Y, angle);
            float a = length / 2, b = width / 2;
            Vector3 Floor(float s, float t) => Ground(x + s * u.X + t * v.X, z + s * u.Z + t * v.Z);
            float low = float.PositiveInfinity, high = float.NegativeInfinity;
            for (float s = -a; s <= a + .99f; s++)
            for (float t = -b; t <= b + .99f; t++)
            {
                float h = Floor(Math.Min(a, s), Math.Min(b, t)).Y;
                low = Math.Min(low, h); high = Math.Max(high, h);
            }
            var origin = new Vector3(x, high + .09f, z + world.RoadZ);
            Vector3 P(float s, float y, float t) => origin + s * u + y * Y + t * v;
            void Box(float s, float y, float t, float w, float h, float d, Color color, Finish finish = Finish.Plain)
                => Block(P(s, y, t), u * (w / 2), Y * (h / 2), v * (d / 2), color, finish);
            float depth = high - low + .52f;
            Box(0, -depth / 2, 0, length + .16f, depth, width + .16f, new("777062"), Finish.Stone);
            var wall = barn ? Weather(new("78523e")) : Weather(Lime);
            Box(0, eaves / 2, 0, length, eaves, width, wall, barn ? Finish.Board : Finish.Stone);
            float rise = b * (barn ? .62f : .81f);
            var ridge = eaves + rise;
            foreach (int sign in new[] { -1, 1 })
            {
                Face(P(a * sign, eaves, -b), P(a * sign, ridge, 0), P(a * sign, eaves, b),
                    sign * u, Weather(Timber), Finish.Board, v, Y);
                var run = (v * b * sign - Y * rise) * (1 + .56f / b);
                Block(P(0, ridge, 0) + run / 2, (a + .52f) * u, .12f * Y, run / 2, roof, Finish.Tile);
                Box(0, eaves - .56f * rise / b - .13f, (b + .52f) * sign, length + 1.07f,
                    .19f, .12f, Timber, Finish.Wood);
                Box(a * sign, eaves + .36f * rise, 0, .11f, .84f, .70f, Iron, Finish.Board);
                for (float s = -a + .12f; s < a; s += 1.3f)
                    Box(s, eaves - .39f, sign * (b + .17f), .13f, .17f, .55f, Timber, Finish.Wood);
            }
            Box(0, ridge + .08f, 0, length + 1.14f, .22f, .26f, roof.Darkened(.18f), Finish.Tile);
            if (!barn)
            {
                Box(-a * .47f, ridge - .18f, .74f, .85f, 2.94f, .75f, new("924d39"), Finish.Brick);
                Box(-a * .47f, ridge + 1.28f, .74f, 1.01f, .2f, .92f, new("514f47"));
            }
            float door = barn ? 3.45f : 1.18f;
            float tall = barn ? Math.Min(eaves - .24f, 3.4f) : 2.16f;
            Box(0, tall / 2, -b - .06f, door + .30f, tall + .18f, .13f, Timber);
            Box(0, tall / 2, -b - .15f, door, tall, .12f, new("433d2e"), Finish.Board);
            if (barn)
            {
                foreach (int sign in new[] { -1, 1 })
                    Block(P(door * .25f * sign, tall * .5f, -b - .23f),
                        u * (door * .24f) + Y * (tall * .46f * sign), Y * .098f, .032f * v, Weather(Timber));
            }
            else
            {
                Block(P(0, tall + .27f, -b - .54f), 1.26f * u, .086f * Y, .71f * v + .22f * Y, roof, Finish.Tile);
                for (int i = 0; i < 3; i++)
                    Box(0, -.11f - i * .17f, -b - .32f - .33f * i, 1.79f, .24f, .42f, new("837e70"), Finish.Stone);
            }

            void Window(Vector3 p, Vector3 right, Vector3 outward)
            {
                void Trim(float offset, float y, float w, float h, float d, Color c)
                    => Block(p + right * offset + y * Y + outward * d, right * w, Y * h, outward * .038f, c);
                Trim(0, 0, .59f, .79f, .024f, Timber);
                Trim(0, 0, .49f, .67f, .075f, new("2b3839"));
                Trim(0, 0, .032f, .67f, .116f, Lime);
                Trim(0, .18f, .49f, .032f, .116f, Lime);
                Trim(0, -.77f, .72f, .07f, .14f, Weather(Lime));
                if (!barn)
                    foreach (int side in new[] { -1, 1 })
                        Trim(side * .88f, 0, .24f, .75f, .064f, new("415244"));
            }
            for (float h = 1.56f; h + .85f < eaves; h += 2.59f)
            foreach (int sign in new[] { -1, 1 })
            {
                Window(P(sign * a * .60f, h, -b), u, -v);
                Window(P(sign * a * .60f, h, b), u, v);
                if (!barn) Window(P(-a, h, sign * b * .49f), v, -u);
            }
        }
    }

    // UVs are measured in metres. The vertex alpha channel selects the opaque surface finish.
    private const string Surface = """
        shader_type spatial;
        render_mode diffuse_burley, specular_disabled;
        float hash(vec2 p) {
            vec3 q = fract(p.xyx * .1031);
            q += dot(q, q.yzx + 33.33);
            return fract((q.x + q.y) * q.z);
        }
        void fragment() {
            float kind = round(COLOR.a * 8.);
            vec3 c = COLOR.rgb;
            float detail = 1. - smoothstep(.025,.45,length(fwidth(UV)));
            float wear = hash(floor(UV * 18.));
            float shade = 1.;
            if (kind == 1. || kind == 6.) {
                vec2 p = kind == 1. ? UV : UV.yx;
                p.y += sin(p.x * 7. + p.y * 4.) * .002;
                shade = .75 + .29 * hash(floor(p * vec2(2.,140.)));
                if (kind == 6.) {
                    shade *= .77 + .29 * hash(vec2(floor(p.y * 4.6),3.));
                    shade *= mix(.32,1.,smoothstep(.0,.055,fract(p.y * 4.6)));
                }
            } else if (kind == 2.) {
                shade = .86 + wear * .15 + .10 * hash(floor(UV * 4.));
            } else if (kind == 3. || kind == 5.) {
                vec2 p = UV * (kind == 3. ? vec2(4.7,3.1) : vec2(3.7,8.5));
                p.x += .5 * mod(floor(p.y),2.);
                vec2 edge = fract(p);
                shade = .77 + .30 * hash(floor(p));
                shade *= mix(kind == 3. ? .56 : 1.34,1.,smoothstep(.0,.10,min(edge.x,edge.y)));
            } else if (kind == 4.) {
                float x = UV.x + .19 * sin(.35 * UV.y);
                float broad = .87 + .12 * sin(2.3 * x) + .10 * sin(.62 * x);
                c *= broad;
                shade = .85 + .24 * sin(13.3 * x) + .23 * wear;
            }
            ALBEDO = c * mix(1.,shade,detail);
            ROUGHNESS = .91;
        }
        """;
}
