using Godot;

namespace Parallax.Client;

internal static partial class CoastSettlements
{
    private enum Finish { Matte, Siding, Tile, Glass, Masonry, Steel, Crop, LaneX, LaneZ, Render, LitGlass, Lantern, Solar }

    private sealed class Batch(bool structures = false)
    {
        private readonly List<Vector3> points = [], normals = [];
        private readonly List<int> triangles = [];
        private readonly List<Color> colors = [];
        private readonly List<Vector2> coords = [];
        public float Floor { private get; set; }

        public void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outside, Color color, Finish finish)
        {
            var normal = (c - a).Cross(b - a).Normalized();
            bool flip = normal.Dot(outside) < 0;
            if (flip) normal = -normal;
            color.A = (int)finish / (structures ? 16f : 8f);
            // Windows use metres from pane centre. Weathering on masonry follows the local floor.
            var reference = finish is Finish.Glass or Finish.LitGlass ? (a + c) * .5f : Y * Floor;
            int k = points.Count;
            void Add(Vector3 p)
            {
                points.Add(p);
                normals.Add(normal);
                colors.Add(color);
                if (structures) coords.Add(new(p.X + p.Z - reference.X - reference.Z, p.Y - reference.Y));
            }
            Add(a); Add(b); Add(c);
            triangles.Add(k); triangles.Add(k + (flip ? 2 : 1)); triangles.Add(k + (flip ? 1 : 2));
            if (d == c) return;
            Add(d);
            triangles.Add(k); triangles.Add(k + (flip ? 3 : 2)); triangles.Add(k + (flip ? 2 : 3));
        }

        public void Block(Vector3 p, Vector3 u, Vector3 v, Vector3 w, Color color, Finish finish = Finish.Matte)
        {
            u *= .5f; v *= .5f; w *= .5f;
            void Side(Vector3 a, Vector3 b, Vector3 n)
            {
                var m = p + n;
                Face(m - a - b, m + a - b, m + a + b, m - a + b, n, color, finish);
            }
            Side(u, v, w); Side(u, v, -w);
            Side(u, w, v); Side(u, w, -v);
            Side(v, w, u); Side(v, w, -u);
        }

        public void Mount(Node3D parent, string name, Material material, bool shadows)
        {
            if (points.Count == 0) return;
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = points.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = triangles.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
            if (structures) arrays[(int)Mesh.ArrayType.TexUV] = coords.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            parent.AddChild(new MeshInstance3D
            {
                Name = name, Mesh = mesh,
                MaterialOverride = material,
                CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On
                    : GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
    }

    private sealed class Builder(Archipelago terrain, Random rng)
    {
        private static readonly Color Wood = new("846849"), Stone = new("837c6e"), Frame = new("efe1bc"),
            Iron = new("434340"), Pane = new("34434c"), Shadow = new("362a21");
        private readonly Batch buildings = new(true), surface = new();

        public void Mount(Node3D parent)
        {
            var houses = new ShaderMaterial { Shader = GD.Load<Shader>("res://CoastCottage.gdshader") };
            houses.SetShaderParameter("grain", terrain.Grain);
            houses.SetShaderParameter("night", terrain.Night);
            houses.SetShaderParameter("raining", terrain.Raining);
            buildings.Mount(parent, "HarbourAndHamlets", houses, true);
            var material = new ShaderMaterial { Shader = new Shader { Code = Paint } };
            material.SetShaderParameter("grain", terrain.Grain);
            surface.Mount(parent, "CropsAndTracks", material, false);
        }

        private Vector3 Ground(Vector3 p, float rise = 0) => new(p.X, terrain.Height(p.X, p.Z) + rise, p.Z);

        private void Window(Vector3 center, Vector3 outward, Color trim, bool occupied, bool shutters, bool planter)
        {
            var along = Y.Cross(outward);
            void Piece(float x, float y, float z, float width, float height, float depth, Color tint,
                Finish kind = Finish.Matte) =>
                buildings.Block(center + along * x + Y * y + outward * z,
                    along * width, Y * height, outward * depth, tint, kind);

            Piece(0, 0, .015f, 1.23f, 1.29f, .055f, Shadow);
            Piece(0, 0, .049f, 1.035f, 1.087f, .024f, Pane, occupied ? Finish.LitGlass : Finish.Glass);
            for (int k = -1; k <= 1; k += 2)
            {
                Piece(.549f * k, 0, .09f, .076f, 1.22f, .128f, trim);
                Piece(0, .57f * k, .094f, 1.12f, .077f, .121f, trim);
                if (!shutters) continue;
                Color shutter = new("46584e");
                Piece(k * .89f, 0, .077f, .49f, 1.21f, .08f, shutter, Finish.Siding);
                Piece(k * .89f, .46f, .129f, .49f, .079f, .047f, shutter.Darkened(.12f));
                Piece(k * .89f, -.46f, .129f, .49f, .079f, .047f, shutter.Darkened(.12f));
            }
            Piece(0, 0, .092f, .043f, 1.08f, .061f, trim);
            Piece(0, .187f, .097f, 1.023f, .045f, .057f, trim);
            Piece(0, .638f, .091f, 1.33f, .091f, .21f, Stone);
            Piece(0, -.656f, .131f, 1.35f, .103f, .329f, Stone);
            if (!planter) return;
            Piece(0, -.75f, .334f, .93f, .185f, .212f, Wood);
            Piece(0, -.705f, .334f, .969f, .036f, .235f, Shadow);
            for (int i = -2; i <= 2; i++)
            {
                float height = i % 2 == 0 ? .18f : .26f;
                var stem = center + along * (i * .155f) - Y * .68f + outward * .351f;
                var rise = Y * height + along * (.043f * i);
                buildings.Block(stem + rise * .5f, along * .124f, rise, outward * .141f, new("50603a"));
                buildings.Block(stem + rise, along * .074f, Y * .066f, outward * .092f,
                    i % 2 == 0 ? new("b96552") : new("cba062"));
            }
        }

        public void Cottage(Vector3 floor, Vector3 front, int style)
        {
            var right = Y.Cross(front);
            bool station = style == 0;
            buildings.Floor = floor.Y;
            // Derive details from the lot, never advancing the layout's random sequence.
            int lot = 7 * Mathf.FloorToInt(floor.X / Step) + 11 * Mathf.FloorToInt(floor.Z / Step) + style;
            Color wall = style switch
            {
                0 => new("9a9c90"), 1 => new("844938"), 2 => new("697974"), _ => new("aa936e")
            };
            Color tile = style == 3 ? new("804937") : station ? new("4e6263") : new("534c45");
            Color trim = style == 3 ? new("697267") : new("b7b197");
            Color zinc = new("51564e");
            var cladding = style == 1 ? Finish.Siding : Finish.Render;
            float w = station ? 2.97f : 2.42f + rng.NextSingle() * .42f;
            float d = 2.02f + rng.NextSingle() * .30f;
            float h = station ? 2.67f : 2.86f;
            float pitch = station ? .31f : .56f;
            Vector3 At(float x, float y, float z) => floor + right * x + Y * y + front * z;
            void Box(float x, float y, float z, float width, float height, float depth, Color color,
                Finish kind = Finish.Matte) =>
                buildings.Block(At(x, y, z), right * width, Y * height, front * depth, color, kind);

            Box(0, -1.12f, 0, w * 2 + .08f, 2.24f, d * 2 + .08f, Stone, Finish.Masonry);
            Box(0, h / 2, 0, w * 2, h, d * 2, wall, cladding);
            Box(0, .046f, 0, w * 2 + .122f, .111f, d * 2 + .122f, Stone.Darkened(.19f));
            float peak = h + pitch * d;
            foreach (int sign in new[] { -1, 1 })
            {
                var apex = At(w * sign, peak, 0);
                buildings.Face(At(w * sign, h, -d), At(w * sign, h, d), apex, apex,
                    right * sign, wall, cladding);
                var slope = front * sign - Y * pitch;
                var up = (Y + front * (pitch * sign)).Normalized();
                float reach = d + .35f;
                var roof = At(0, peak, 0) + slope * (reach / 2);
                buildings.Block(roof, right * (w * 2 + .66f), up * .15f, slope * reach, tile,
                    station ? Finish.Steel : Finish.Tile);
                buildings.Block(roof + slope * (reach * .5f), right * (w * 2 + .7f), up * .17f,
                    slope * .07f, Shadow);
                // Folded gutter, elbow, downpipe and two wall clamps.
                float eave = h - .35f * pitch, pipe = sign * (w - .161f);
                Box(0, eave - .061f, sign * (reach + .056f), w * 2 + .64f, .093f, .115f, zinc);
                Box(0, eave - .024f, sign * (reach + .116f), w * 2 + .64f, .024f, .036f, Iron);
                var elbow = At(pipe, eave - .215f, sign * (d + .25f));
                buildings.Block(elbow, right * .076f, Y * .09f, front * .317f + Y * (sign * .26f), zinc);
                Box(pipe, (eave - .37f) / 2, sign * (d + .092f), .075f, eave - .27f, .076f, zinc);
                Box(pipe, .46f, sign * (d + .092f), .11f, .041f, .136f, Iron);
                Box(pipe, 2.02f, sign * (d + .092f), .11f, .041f, .136f, Iron);
                if (station && sign == 1)
                {
                    for (int k = -1; k <= 1; k++)
                    {
                        var panel = roof + right * (k * 1.29f) + up * .13f;
                        buildings.Block(panel, right * 1.24f, up * .09f, slope * 1.61f, Frame);
                        buildings.Block(panel + up * .05f, right * 1.18f, up * .03f, slope * 1.55f,
                            new("283549"), Finish.Solar);
                        buildings.Block(panel + up * .07f, right * 1.18f, up * .02f, slope * .03f, Iron);
                    }
                }
                if (!station)
                {
                    Box(sign * w, h + .24f, 0, .07f, .34f, .52f, Shadow);
                    for (int slat = 0; slat < 4; slat++)
                        Box(sign * (w + .052f), h + .119f + slat * .081f, 0, .062f, .037f, .56f, zinc);
                }
                Window(At(sign * w, 1.47f, 0), right * sign, trim, (lot + sign) % 3 != 0, !station, false);

                for (int side = -1; side <= 1; side += 2)
                {
                    float cx = side * (w - .92f);
                    Window(At(cx, 1.49f, sign * d), front * sign, trim, (lot + sign + side) % 3 != 0,
                        false, !station && side == (lot % 2 == 0 ? 1 : -1));
                }
            }
            Box(0, peak + .06f, 0, w * 2 + .74f, .17f, .22f, tile.Lightened(.11f));
            if (!station)
            {
                Box(-1.41f, peak + .01f, -.61f, .44f, 1.58f, .48f, Stone, Finish.Masonry);
                Box(-1.41f, peak + .78f, -.61f, .61f, .14f, .61f, Iron);
            }
            Box(0, 1.08f, d + .05f, 1.17f, 2.16f, .12f, trim);
            Box(0, 1.03f, d + .13f, 1, 2.06f, .09f, station ? new("aa581e") : new("425245"));
            Box(0, 1.59f, d + .18f, .72f, .59f, .04f, Pane, Finish.LitGlass);
            Box(.37f, 1.02f, d + .21f, .18f, .05f, .11f, Frame);
            Box(0, 2.27f, d + .43f, 1.54f, .11f, .97f, tile);
            Box(-.758f, 1.83f, d + .116f, .17f, .071f, .197f, Iron);
            Box(-.758f, 1.722f, d + .139f, .114f, .17f, .11f, Frame, Finish.Lantern);
            Box(-.758f, 1.62f, d + .139f, .133f, .037f, .133f, Iron);
            for (int k = 0; k < 4; k++)
                Box(0, -1.33f - k * .16f, d + .26f + k * .3f, 1.44f, 2.58f, .31f, Stone);
        }

        // Follow the relief's 3/8/13 m cuts exactly. The two ruts are shaded on one surface so
        // that the grass between them can be irregular without separate overlapping strips.
        public void Track(Vector2I start, Vector2I dir)
        {
            var p = Axis(start) * Step;
            var u = Axis(dir);
            var v = Y.Cross(u) * 1.94f;
            var kind = dir == East ? Finish.LaneX : Finish.LaneZ;
            float bias = dir == East ? .026f : .036f;
            foreach (float end in new[] { 3f, 8f, 13f, Step })
            {
                var q = Axis(start) * Step + u * end;
                surface.Face(Ground(p - v, bias), Ground(p + v, bias), Ground(q + v, bias),
                    Ground(q - v, bias), Y, new("b29b72"), kind);
                p = q;
            }
        }

        public void Garden(Vector3 p)
        {
            // Match the terrain diagonal, including maps that omit the half-cell relief samples.
            var crop = rng.Next(2) == 0 ? new Color("687444") : new("8f7b4e");
            int span = terrain.Width * terrain.Depth <= 4096 * Step * Step ? 5 : 10;
            for (int i = -5; i < 5; i += span)
            for (int j = -5; j < 5; j += span)
            {
                var a = p + X * i + Z * j;
                surface.Face(Ground(a, .03f), Ground(a + X * span, .03f),
                    Ground(a + (X + Z) * span, .03f), Ground(a + Z * span, .03f), Y, crop, Finish.Crop);
            }
            var last = Ground(p - X * 4.9f - Z * 5);
            for (int j = -5; j <= 5; j++)
            {
                var q = Ground(p - X * 4.9f + Z * j);
                buildings.Block(q + Y * .32f, X * .09f, Y * .94f, Z * .09f, Wood);
                if (j > -5)
                {
                    buildings.Block((q + last) * .5f + Y * .51f, X * .06f, Y * .12f, q - last, Wood);
                    buildings.Block((q + last) * .5f + Y * .24f, X * .06f, Y * .09f, q - last, Wood);
                }
                last = q;
            }
        }

        public void Pier(Vector3 center, Vector3 seaward)
        {
            var side = Y.Cross(seaward);
            var landing = center + seaward * 1.5f + Y * (terrain.Sea + .82f);
            var bank = Ground(center - seaward * 4.85f, .13f);
            // A gangway reaches the shore. Cap the T-head 3.75 m before the first water lane.
            var end = landing + seaward * 2.75f;
            void Beam(Vector3 a, Vector3 b, float width, float height, Color color) =>
                buildings.Block((a + b) * .5f, side * width, Y * height, b - a, color);
            void Timber(Vector3 p)
            {
                var foot = Ground(p, -.32f);
                float height = Math.Max(.5f, p.Y + .46f - foot.Y);
                buildings.Block(foot + Y * (.5f * height), side * .19f, Y * height, seaward * .19f, Wood);
                buildings.Block(p + Y * .38f, side * .22f, Y * .1f, seaward * .22f, Frame);
            }
            for (int k = -1; k <= 1; k += 2)
            {
                var offset = side * (.89f * k);
                Beam(bank + offset - Y * .16f, landing + offset - Y * .16f, .2f, .21f, Shadow);
                Beam(landing + offset - Y * .16f, end + offset - Y * .16f, .2f, .21f, Shadow);
                Timber(bank + offset);
                Timber((bank + landing) * .5f + offset);
                Timber(landing + offset);
                Timber(landing + side * (2.21f * k) + seaward * .22f);
                Timber(end + side * (2.21f * k) - seaward * .22f);
                Beam(bank + offset + Y * .27f, landing + offset + Y * .27f, .058f, .065f, Wood);
                Beam(landing + side * (k * 2.04f) - Y * .16f, end + side * (k * 2.04f) - Y * .16f,
                    .2f, .21f, Shadow);
            }
            void Deck(Vector3 a, Vector3 b, int count, float width)
            {
                var plank = (b - a) / count;
                for (int i = 0; i < count; i++)
                {
                    var p = a + plank * i;
                    Beam(p, p + plank * .966f, width, .11f, new Color("b9976d").Darkened(rng.NextSingle() * .24f));
                }
            }
            Deck(bank, landing, 26, 1.98f);
            Deck(landing, end, 12, 4.74f);
            var crate = landing + side * 1.36f + seaward * .99f + Y * .38f;
            buildings.Block(crate, side * 1.01f, Y * .65f, seaward * .85f, Wood, Finish.Siding);
            for (int k = -1; k <= 1; k += 2)
                buildings.Block(crate + side * (.31f * k), side * .07f, Y * .68f, seaward * .89f, Iron);
            var pole = end - side * 1.31f - seaward * .23f;
            buildings.Block(pole + Y * .64f, side * .08f, Y * 1.28f, seaward * .08f, Frame);
            // Painted life ring on the outer post.
            var hub = pole + Y * .86f + seaward * .12f;
            for (int i = 0; i < 16; i++)
            {
                float a = i * Mathf.Tau / 16;
                var radial = side * Mathf.Sin(a) + Y * Mathf.Cos(a);
                buildings.Block(hub + radial * .31f, radial * .12f, radial.Cross(seaward) * .143f,
                    seaward * .12f, i % 4 == 0 ? Frame : new("e25424"));
            }
        }
    }

    private const string Paint = """
        shader_type spatial;
        render_mode diffuse_burley, specular_schlick_ggx;
        uniform sampler2D grain : filter_linear_mipmap_anisotropic, repeat_enable;
        varying vec3 world;
        void vertex() {
            world = (MODEL_MATRIX * vec4(VERTEX, 1.)).xyz;
        }
        void fragment() {
            float kind = round(COLOR.a * 8.);
            vec2 p = world.xz + world.y * vec2(.23,.35);
            float coarse = texture(grain, p * .072).r;
            float fine = texture(grain, p * .63).r;
            float blade = texture(grain, p * 1.84).r;
            float detail = 1. - smoothstep(.02, .36, length(fwidth(world)));
            vec3 tint = COLOR.rgb * (.68 + .29 * coarse + .24 * fine + .16 * blade);
            if (kind == 6.) {
                float phase = world.x * 9.2 + world.z * .09 + (fine - .5) * .92;
                float row = sin(phase) * .67 + fine * .48 + blade * .43;
                vec3 leaves = tint * (.73 + .48 * blade + .36 * coarse);
                vec3 soil = vec3(.385,.306,.204) * (.69 + .29 * coarse + .28 * fine + .23 * blade);
                tint = mix(leaves, soil, (.14 + detail * .57) * smoothstep(.32,1.23,row));
                tint *= .89 + .14 * sin(world.x * 2.31 + .07 * world.z + .58 * fine);
                NORMAL = normalize(NORMAL + (VIEW_MATRIX * vec4(.13 * cos(phase) + .15 * (fine - .5),
                    .0,.13 * (blade - .5), .0)).xyz * detail);
            } else if (kind >= 7.) {
                vec2 track = kind == 7. ? world.zx : world.xz;
                float bend = .31 * sin(.17 * track.y + .18 * track.x);
                float x = abs(mod(track.x + 8.,16.) - 8. + bend + (coarse - .5) * .43);
                float width = 1.04 + .36 * fine + .28 * blade;
                if (x > width) { discard; }
                float rut = 1. - smoothstep(.12,.39,abs(x - .75) + (blade - .5) * .17);
                tint = mix(tint * vec3(.77,.83,.59), tint * 1.12, rut);
                tint *= .87 + .21 * fine + .09 * blade;
            }
            ALBEDO = tint;
            ROUGHNESS = .9;
            SPECULAR = .11;
        }
        """;
}
