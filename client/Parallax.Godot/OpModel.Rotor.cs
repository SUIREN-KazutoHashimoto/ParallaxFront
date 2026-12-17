using System.Runtime.CompilerServices;
using Godot;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    // Only the display clock and the airframe's own motion reach the moving parts.
    internal static Node3D OperationAircraft(bool helicopter, Color team, Archipelago terrain)
    {
        var cache = Airlift.Cache.GetOrCreateValue(terrain.Grain);
        if (!cache.TryGetValue((helicopter, team), out var kit))
            cache[(helicopter, team)] = kit = Airlift.Build(helicopter, team, terrain);
        var root = new Node3D { Name = helicopter ? "UtilityHelicopter" : "CargoAircraft" };
        void RotorPart(string name, Mesh mesh, Vector3 center, float radius)
        {
            var rotor = new MeshInstance3D
            {
                Name = name, Mesh = mesh, Position = center, MaterialOverride = kit.Paint
            };
            root.AddChild(rotor);
            // A very short translucent trailing edge softens blade strobing close to the camera.
            rotor.AddChild(new MeshInstance3D
            {
                Name = "Shutter", Mesh = kit.Sweep, MaterialOverride = kit.Silk,
                Scale = Vector3.One * radius, VisibilityRangeEnd = radius * 57,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
        if (helicopter)
        {
            RotorPart("MainRotor", kit.First, Airlift.Mast, 6.5f);
            RotorPart("TailRotor", kit.Second, Airlift.TailHub, .97f);
        }
        else
        {
            RotorPart("PortPropeller", kit.First, Airlift.Prop(-1), 1.97f);
            RotorPart("StarboardPropeller", kit.Second, Airlift.Prop(1), 1.97f);
        }
        root.AddChild(new MeshInstance3D { Name = "Body", Mesh = kit.Hull, MaterialOverride = kit.Paint });
        root.AddChild(new MeshInstance3D { Name = "Glass", Mesh = kit.Glass, MaterialOverride = kit.Canopy });
        PoseAircraft(root, helicopter, 0, 0);
        return root;
    }

    internal static void PoseAircraft(Node3D model, bool helicopter, float seconds, float speed)
    {
        float load = Mathf.Clamp(speed, 0, 1);
        // Constant-speed hubs. A small cyclic tilt responds to speed, independently of phase.
        float Angle(double rate) => (float)(seconds * rate % 1 * Math.Tau);
        var first = model.GetChild<Node3D>(0);
        var second = model.GetChild<Node3D>(1);
        // A stopped display uses zero time and may override the translucent finish.
        first.GetChild<Node3D>(0).Visible = seconds > 0;
        second.GetChild<Node3D>(0).Visible = seconds > 0;
        if (helicopter)
        {
            first.Basis = new Basis(Vector3.Back, -.052f * load) * new Basis(Vector3.Up, Angle(3.81));
            second.Basis = new Basis(Vector3.Right, -Mathf.Pi / 2) * new Basis(Vector3.Up, Angle(9.17));
        }
        else
        {
            var axis = new Basis(Vector3.Back, -Mathf.Pi / 2);
            first.Basis = axis * new Basis(Vector3.Up, Angle(6.49));
            second.Basis = axis * new Basis(Vector3.Up, Angle(6.49) + .74f);
        }
    }

    private static class Airlift
    {
        internal sealed record Model(Mesh Hull, Mesh Glass, Mesh First, Mesh Second, Mesh Sweep,
            ShaderMaterial Paint, ShaderMaterial Canopy, StandardMaterial3D Silk);
        internal static readonly ConditionalWeakTable<Texture2D, Dictionary<(bool, Color), Model>> Cache = new();
        internal static readonly Vector3 Mast = new(.43f, 2.309f, 0);
        internal static readonly Vector3 TailHub = new(-7.508f, 1.36f, -.422f);
        internal static Vector3 Prop(int side) => new(4.67f, .926f, 4.93f * side);
        private static readonly Color Ink = new("202832"), Seal = new("384451"), Slate = new("6e7f88"),
            Blue = new("48616b"), Pearl = new("c5cdd0"), Mist = new("97aab4"), Marine = new("435f56"),
            Sun = new("fac45a"), Cream = new("fff2ce"), Pane = new("223d4d"), Green = new("62daa9"),
            Bronze = new("6b6256"), Buckle = new("717775");

        internal static Model Build(bool helicopter, Color team, Archipelago terrain)
        {
            Parts hull = new(), glass = new();
            if (helicopter) Lift(hull, glass, team);
            else Freighter(hull, glass, team);
            var first = Blades(helicopter ? 6.5f : 1.97f, team);
            var second = helicopter ? Blades(.97f, team) : first;
            var silk = new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled, VertexColorUseAsAlbedo = true
            };
            return new(hull.Mesh(), glass.Mesh(), first, second, Sweep(),
                Coating(terrain, "air"), Coating(terrain, "air", glass: true), silk);
        }

        // The local rotor axis is +Y, including the tail and both forward-facing propellers.
        private static Mesh Blades(float span, Color team)
        {
            Parts p = new();
            bool main = span > 3, prop = !main && span > 1;
            float width = main ? .195f : prop ? .179f : .081f;
            float hub = main ? .279f : prop ? .262f : .119f;
            p.Rod(Seal, Vector3.Down * .073f, Vector3.Up * .076f, hub, 16);
            p.Rod(Alloy, Vector3.Up * .057f, Vector3.Up * .108f, hub * .76f, 16);
            if (prop)
            {
                Vector3[] Cap(float y, float r) => Enumerable.Range(0, 20)
                    .Select(i => new Vector3(Mathf.Cos(i * Mathf.Tau / 20) * r, y, Mathf.Sin(i * Mathf.Tau / 20) * r)).ToArray();
                p.Loft([Cap(.01f, .276f), Cap(.192f, .241f), Cap(.341f, .148f), Cap(.436f, .034f)],
                    (r, _) => r == 1 ? team : Slate);
            }
            for (int k = 0; k < 4; k++)
            {
                var frame = new Basis(Vector3.Up, k * Mathf.Pi / 2);
                Vector3[] Station(float r, float chord, float sweep)
                {
                    float lift = main ? .108f * r * r : 0;
                    var ring = new Vector3[10];
                    for (int j = 0; j < ring.Length; j++)
                    {
                        float a = Mathf.Tau * j / ring.Length;
                        float z = Mathf.Cos(a) * width * chord;
                        float y = width * .118f * Mathf.Sin(a) - z * (prop ? .64f - .43f * r : .126f);
                        ring[j] = frame * new Vector3(span * r, lift + y, z + sweep * width);
                    }
                    return ring;
                }
                p.Loft([Station(.115f, .37f, 0), Station(.225f, .83f, 0), Station(.595f, 1, .035f),
                    Station(.83f, .91f, .139f), Station(.875f, .89f, .181f),
                    Station(.955f, .774f, .36f), Station(1, .427f, .54f)],
                    (r, j) => r == 5 ? Sun : r == 3 ? Cream : j == 5 ? Slate : Ink);
                p.Rod(Seal, frame.X * (hub * .47f), frame.X * (span * .17f), width * .39f, 8);
                if (!main) continue;
                p.Rod(Alloy, frame.X * .299f, frame.X * .585f, .095f, 10);
                p.Box(Graphite, frame.X * .416f, new(.225f, .214f, .248f), frame);
                p.Rod(Alloy, frame * new Vector3(.38f, -.318f, .11f), frame * new Vector3(.73f, 0, .064f), .029f, 6);
            }
            return p.Mesh();
        }

        private static Mesh Sweep()
        {
            Parts p = new();
            Vector3 Point(float a, float r) => new(Mathf.Cos(a) * r, .006f, Mathf.Sin(a) * r);
            for (int k = 0; k < 4; k++)
            for (int i = 0; i < 6; i++)
            {
                float a = k * Mathf.Pi / 2 + i * .076f, b = a + .076f;
                var tint = new Color(Ink, .134f - i * .021f);
                p.Quad(tint, Point(a, .235f), Point(a, .993f), Point(b, .993f), Point(b, .235f), Vector3.Up);
            }
            return p.Mesh();
        }

        // A softly squared cross-section gives both cabins a proper floor and straight door jambs.
        private static Vector3[] Section(float x, float y, float w, float h, float z = 0, float power = .72f)
        {
            static float Bend(float v, float exponent) => Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), exponent);
            var section = new Vector3[24];
            for (int i = 0; i < section.Length; i++)
            {
                float a = Mathf.Tau * i / section.Length;
                section[i] = new(x, y + h * Bend(Mathf.Cos(a), power), z + w * Bend(Mathf.Sin(a), power));
            }
            return section;
        }

        // Panel strips use the same stations as the fuselage, so the glass stays on the
        // compound curve. A gasket surrounds each pane and a second rib splits the windscreen.
        private static void Windscreen(Parts p, Parts g, Vector3[][] shell, int start, int end, bool helicopter)
        {
            float radius = helicopter ? .022f : .033f;
            int last = helicopter ? 7 : 6;
            foreach (int side in Sides)
            {
                Vector3 At(int s, int j)
                {
                    var row = shell[s];
                    var v = row[(24 + side * j) % 24];
                    var center = (row[0] + row[12]) * .5f;
                    return v + (v - center).Normalized() * radius + Vector3.Right * radius;
                }
                for (int i = start; i < end; i++)
                for (int j = i >= end - 2 ? 0 : 1; j < last; j++)
                {
                    var a = At(i, j); var b = At(i + 1, j); var c = At(i + 1, j + 1); var d = At(i, j + 1);
                    var normal = new Vector3(.76f, Mathf.Cos((j + .5f) * Mathf.Pi / 12), side * .83f);
                    g.Quad(Pane, a, b, c, d, normal);
                    if (j == 4 || j == 1 && i < end - 2 || j == 0 && side > 0)
                        p.Rod(Seal, a, b, radius, 7);
                    if (j == last - 1) p.Rod(Ink, c, d, radius * 1.19f, 7);
                    if (i == start || i == end - 2) p.Rod(Seal, a, d, radius * 1.38f, 7);
                    if (i == end - 1) p.Rod(Ink, b, c, radius * 1.12f, 7);
                }
                var foot = At(end, 3);
                var elbow = At(end - 1, 3).Lerp(At(end - 1, 4), .42f) + Vector3.Right * radius * 2;
                p.Rod(Ink, foot, elbow, radius * .46f, 6);
                p.Rod(Ink, elbow, elbow.Lerp(At(end - 2, 3), .82f), radius * .49f, 6);
            }
        }

        private static void Port(Parts p, Parts g, Vector3 at, float width, float height)
        {
            float s = Mathf.Sign(at.Z);
            Vector2[] Bevel(float w, float h)
            {
                float l = at.X - w, r = at.X + w, b = at.Y - h, t = at.Y + h;
                float d = Mathf.Min(w, h) * .29f;
                return [new(l + d, b), new(r - d, b), new(r, b + d), new(r, t - d),
                    new(r - d, t), new(l + d, t), new(l, t - d), new(l, b + d)];
            }
            p.Panel(Ink, at.Z, .048f, Bevel(width * .5f, height * .5f));
            g.Panel(Pane, at.Z + .026f * s, .015f, Bevel(width * .5f - .033f, height * .5f - .033f));
        }

        private static void Lift(Parts p, Parts g, Color team)
        {
            Vector3[][] shell =
            [
                Section(-8.5f, 1.156f, .047f, .059f), Section(-8.27f, 1.134f, .16f, .179f),
                Section(-7.53f, 1.046f, .209f, .244f), Section(-6.95f, .96f, .241f, .264f),
                Section(-6.81f, .946f, .252f, .271f), Section(-6.31f, .878f, .284f, .292f),
                Section(-6.18f, .863f, .289f, .305f), Section(-4.18f, .614f, .388f, .408f),
                Section(-3.21f, .49f, .451f, .46f), Section(-2.46f, .347f, .61f, .573f),
                Section(-1.86f, .158f, .883f, .889f), Section(-1.26f, -.011f, 1.09f, 1.104f),
                Section(-.863f, -.045f, 1.167f, 1.166f), Section(-.513f, -.045f, 1.178f, 1.182f),
                Section(1.924f, -.045f, 1.178f, 1.182f), Section(2.273f, -.04f, 1.157f, 1.173f),
                Section(3.272f, -.058f, 1.125f, 1.124f), Section(3.73f, -.104f, 1.07f, 1.029f),
                Section(4.208f, -.132f, .961f, .917f), Section(4.773f, -.235f, .785f, .711f),
                Section(5.176f, -.343f, .556f, .473f), Section(5.436f, -.431f, .241f, .19f),
                Section(5.5f, -.458f, .041f, .032f)
            ];
            p.Loft(shell, (r, j) => r switch
            {
                3 or 5 => Cream, 4 or 12 => team, 21 => Ink,
                _ when j is >= 9 and <= 14 => Seal,
                _ when j is 7 or 16 && r >= 9 => team,
                _ when j is 8 or 15 && r >= 9 => Pearl,
                _ when j is 0 or 23 && r > 14 => Ink,
                _ => r is 9 or 19 ? Sage : Marine
            });
            Windscreen(p, g, shell, 15, 20, true);
            // Shrouded transmission and exposed swash plate. Both rotor meshes pivot at the bearings.
            p.Loft([Section(-2.12f, 1.04f, .14f, .09f), Section(-.99f, 1.168f, .69f, .352f),
                Section(.354f, 1.265f, .651f, .496f), Section(1.3f, 1.12f, .606f, .388f),
                Section(2.256f, 1.019f, .373f, .161f)], (r, _) => r == 3 ? Sage : Olive);
            p.Rod(Seal, Mast - Vector3.Up * .761f, Mast - Vector3.Up * .406f, .307f, 20);
            p.Rod(Alloy, Mast - Vector3.Up * .426f, Mast, .115f, 16);
            p.Rod(Ink, Mast - Vector3.Up * .352f, Mast - Vector3.Up * .294f, .401f, 20);
            p.Rod(Alloy, TailHub, TailHub + Vector3.Back * .465f, .147f, 14);
            p.Panel(Marine, 0, .174f, [new(-8.49f, 1.023f), new(-6.933f, .902f),
                new(-7.81f, 2.394f), new(-8.283f, 2.394f)]);
            p.Panel(team, 0, .186f, [new(-8.379f, 1.926f), new(-7.524f, 1.926f),
                new(-7.752f, 2.317f), new(-8.317f, 2.317f)]);
            p.Panel(Seal, 0, .139f, [new(-8.197f, 1.12f), new(-7.373f, .96f),
                new(-7.923f, .113f), new(-8.162f, .113f)]);
            g.Box(Red, new(-8.024f, 2.407f, 0), new(.154f, .069f, .115f));
            foreach (int side in Sides)
            {
                float s = side;
                Vector3 Engine(float x, float y) => new(x, y, s * .659f);
                Vector3[] Cowling(float x, float y, float w, float h) => Section(x, y, w, h, s * .659f, .88f);
                p.Loft([Cowling(-1.935f, 1.261f, .195f, .201f), Cowling(-1.772f, 1.235f, .278f, .265f),
                    Cowling(-1.03f, 1.196f, .355f, .337f), Cowling(.745f, 1.234f, .379f, .356f),
                    Cowling(1.343f, 1.258f, .319f, .302f), Cowling(1.476f, 1.27f, .283f, .234f)],
                    (r, _) => r switch { 0 => Ink, 1 or 4 => Slate, _ => Sage });
                p.Rod(Ink, Engine(1.46f, 1.277f), Engine(1.512f, 1.277f), .211f, 18);
                p.Rod(Bronze, Engine(-1.862f, 1.266f), Engine(-2.184f, 1.332f), .199f, 18);
                p.Rod(Ink, Engine(-2.181f, 1.332f), Engine(-2.203f, 1.336f), .172f, 18);
                for (int k = 0; k < 6; k++)
                    p.Box(Seal, new(-.64f + .115f * k, 1.23f, s * 1.019f), new(.054f, .219f, .034f),
                        new Basis(Vector3.Back, -.174f));
                // Cabin rails, inset sliding door, lower rub strip and a separate front quarter window.
                p.Box(Ink, new(.714f, -.013f, 1.15f * s), new(2.248f, 1.5f, .071f));
                p.Box(Marine, new(.714f, -.02f, 1.171f * s), new(2.187f, 1.421f, .059f));
                p.Box(team, new(.714f, -.484f, 1.205f * s), new(2.18f, .197f, .016f));
                p.Box(Ivory, new(.714f, -.617f, 1.205f * s), new(2.181f, .033f, .018f));
                p.Box(Alloy, new(.288f, .704f, 1.164f * s), new(3.236f, .055f, .069f));
                p.Box(Seal, new(1.641f, -.234f, 1.221f * s), new(.215f, .087f, .047f));
                p.Box(Alloy, new(1.643f, -.221f, 1.248f * s), new(.153f, .027f, .023f));
                Port(p, g, new(.141f, .277f, 1.202f * s), .872f, .646f);
                Port(p, g, new(1.195f, .277f, 1.202f * s), .934f, .646f);
                Port(p, g, new(2.031f, .198f, 1.166f * s), .307f, .621f);
                for (int i = 0; i < 2; i++)
                {
                    float x = -.254f + i * 1.937f;
                    p.Rod(Buckle, new(x, -.689f, s * 1.075f), new(x, -.908f, s * 1.393f), .026f, 7);
                }
                p.Box(Seal, new(.716f, -.913f, s * 1.379f), new(2.174f, .044f, .183f));
                // Paired bow legs carry the full-length curved skid shoes.
                Vector3 Runner(float x, float y) => new(x, y, s * 1.407f);
                foreach (float x in new[] { -.808f, 2.684f })
                {
                    p.Rod(Seal, new(x, -.923f, s * .706f), Runner(x - .056f, -1.674f), .083f, 10);
                    p.Rod(Alloy, Runner(x - .179f, -1.659f), Runner(x + .083f, -1.659f), .102f, 12);
                }
                p.Rod(Ink, Runner(-1.957f, -1.664f), Runner(3.39f, -1.664f), .084f, 12);
                p.Rod(Ink, Runner(3.378f, -1.664f), Runner(3.758f, -1.532f), .081f, 12);
                p.Rod(team, Runner(3.747f, -1.535f), Runner(4.05f, -1.263f), .077f, 12);
                p.Rod(Alloy, Runner(-1.98f, -1.664f), Runner(-1.818f, -1.664f), .089f, 12);
                p.Loft([Foil(side, .17f, -4.24f, -5.59f, .648f, .088f),
                    Foil(side, 1.735f, -4.735f, -5.564f, .734f, .059f),
                    Foil(side, 1.911f, -4.81f, -5.558f, .746f, .046f)], (r, _) => r == 1 ? team : Marine);
                g.Box(side > 0 ? Green : Red, new(-5.13f, .754f, 1.92f * s), new(.165f, .063f, .047f));
            }
        }

        private static Vector3[] Foil(int side, float span, float leading, float trailing, float y, float depth)
        {
            var ring = new Vector3[24];
            for (int i = 0; i < ring.Length; i++)
            {
                float a = Mathf.Tau * i / ring.Length;
                float chord = .5f - .5f * Mathf.Cos(a);
                float lift = Mathf.Sin(a) * (1 - .68f * chord) + .44f * chord * (1 - chord);
                ring[i] = new(Mathf.Lerp(leading, trailing, chord), y + lift * depth, span * side);
            }
            return ring;
        }

        private static void Freighter(Parts p, Parts g, Color team)
        {
            Vector3[][] fuselage =
            [
                Section(-12, 1.965f, .035f, .044f), Section(-11.67f, 1.939f, .179f, .204f),
                Section(-10.194f, 1.744f, .496f, .364f), Section(-8.82f, 1.52f, .69f, .49f),
                Section(-7.024f, 1.126f, .961f, .716f), Section(-6.527f, .997f, 1.059f, .821f),
                Section(-6.389f, .956f, 1.093f, .864f), Section(-5.71f, .731f, 1.271f, 1.073f),
                Section(-5.585f, .69f, 1.305f, 1.111f), Section(-4.104f, .205f, 1.536f, 1.514f),
                Section(-3.162f, .03f, 1.634f, 1.697f), Section(-1.672f, .03f, 1.643f, 1.706f),
                Section(3.792f, .03f, 1.643f, 1.706f), Section(5.613f, .03f, 1.634f, 1.697f),
                Section(7.486f, .029f, 1.59f, 1.654f), Section(8.497f, .008f, 1.53f, 1.578f),
                Section(9.18f, -.045f, 1.451f, 1.481f), Section(9.814f, -.207f, 1.295f, 1.267f),
                Section(10.339f, -.368f, 1.123f, 1.052f), Section(10.828f, -.528f, .914f, .781f),
                Section(11.393f, -.574f, .652f, .568f), Section(11.55f, -.573f, .566f, .508f),
                Section(11.96f, -.562f, .137f, .141f), Section(12, -.561f, .028f, .028f)
            ];
            p.Loft(fuselage, (r, j) => r switch
            {
                5 or 7 => Cream, 6 or 20 => team, 21 or 22 => Slate,
                _ when j is 7 or 16 && r is >= 8 and <= 19 => team,
                _ when j is 8 or 15 => Blue,
                _ when j is >= 9 and <= 14 => Mist,
                _ when j is 0 or 23 && r is >= 15 and <= 19 => Seal,
                _ => Pearl
            });
            Windscreen(p, g, fuselage, 15, 19, false);
            // Dorsal wing saddle and the undercut aft loading ramp.
            p.Loft([Section(-3.757f, 1.487f, .439f, .111f), Section(-2.104f, 1.632f, 1.026f, .284f),
                Section(.714f, 1.711f, 1.182f, .417f), Section(2.68f, 1.636f, .94f, .296f),
                Section(3.739f, 1.558f, .476f, .11f)], (_, _) => Mist);
            p.Panel(Seal, 0, 1.888f, [new(-6.741f, .273f), new(-4.219f, -1.262f),
                new(-3.49f, -1.615f), new(-3.21f, -.893f), new(-6.57f, .687f)]);
            // Swept fin, contrasting cap and an inset rudder seam.
            p.Panel(Mist, 0, .338f, [new(-11.437f, 1.894f), new(-7.258f, 1.61f),
                new(-9.936f, 5.69f), new(-11.784f, 5.69f)]);
            p.Panel(team, 0, .349f, [new(-11.632f, 4.012f), new(-8.847f, 4.012f),
                new(-9.548f, 5.068f), new(-11.719f, 5.068f)]);
            p.Panel(Blue, 0, .354f, [new(-11.723f, 5.125f), new(-9.596f, 5.125f),
                new(-9.951f, 5.67f), new(-11.77f, 5.67f)]);
            foreach (int side in Sides)
            {
                float s = side;
                p.Rod(Slate, new(-10.619f, 2.154f, .182f * s), new(-11.251f, 5.541f, .182f * s), .026f, 6);
                p.Panel(Cream, .184f * s, .01f, [new(-10.904f, 4.831f), new(-10.019f, 4.142f),
                    new(-9.762f, 4.142f), new(-10.602f, 4.831f)]);
                p.Loft([Foil(side, 0, -9.078f, -11.911f, 5.243f, .199f),
                    Foil(side, 1.316f, -9.379f, -11.938f, 5.249f, .153f),
                    Foil(side, 4.122f, -10.353f, -11.942f, 5.316f, .115f),
                    Foil(side, 4.612f, -10.558f, -11.908f, 5.34f, .071f)],
                    (r, i) => r == 2 ? team : i is >= 9 and <= 15 ? Slate : Mist);
                // Door surround, grip, inspection ports, longitudinal seam and lower fairings.
                p.Box(Slate, new(4.918f, -.208f, s * 1.604f), new(1.237f, 1.866f, .089f));
                p.Box(Pearl, new(4.918f, -.203f, s * 1.619f), new(1.169f, 1.793f, .077f));
                p.Box(team, new(4.918f, -.654f, s * 1.66f), new(1.167f, .334f, .012f));
                p.Box(Seal, new(5.271f, -.207f, s * 1.673f), new(.227f, .058f, .027f));
                Port(p, g, new(4.926f, .214f, 1.667f * s), .556f, .511f);
                Port(p, g, new(7.487f, .205f, 1.591f * s), .409f, .477f);
                for (int i = 0; i < 6; i++)
                    Port(p, g, new(-2.32f + 1.077f * i, .253f, s * 1.64f), .402f, .448f);
                p.Box(Slate, new(.486f, -.18f, s * 1.648f), new(6.909f, .022f, .014f));
                Vector3[] Bulge(float x, float w, float h) => Section(x, -.996f, w, h, s * 1.399f);
                p.Loft([Bulge(-3.38f, .051f, .109f), Bulge(-2.61f, .473f, .465f),
                    Bulge(-1.81f, .62f, .542f), Bulge(.974f, .618f, .553f),
                    Bulge(1.708f, .37f, .375f), Bulge(2.371f, .041f, .069f)],
                    (r, j) => j is > 7 and < 17 ? Slate : r == 1 ? team : Mist);
                p.Box(Blue, new(-.48f, -1.537f, 1.412f * s), new(2.712f, .036f, .527f));
                p.Box(Ink, new(-.48f, -1.555f, 1.412f * s), new(.021f, .018f, .527f));
                Airfoil(p, g, side, team);
            }
        }

        private static void Airfoil(Parts p, Parts g, int side, Color team)
        {
            float s = side;
            Vector3[][] wing =
            [
                Foil(side, 0, 2.916f, -2.172f, 1.708f, .386f),
                Foil(side, 1.529f, 2.778f, -2.114f, 1.687f, .354f),
                Foil(side, 4.93f, 2.655f, -1.888f, 1.633f, .332f),
                Foil(side, 7.432f, 2.402f, -1.738f, 1.631f, .289f),
                Foil(side, 9.67f, 2.038f, -1.599f, 1.682f, .221f),
                Foil(side, 10.514f, 1.864f, -1.507f, 1.725f, .201f),
                Foil(side, 10.71f, 1.824f, -1.483f, 1.735f, .199f),
                Foil(side, 12.896f, 1.138f, -1.218f, 1.882f, .144f),
                Foil(side, 13.313f, .817f, -1.113f, 1.954f, .108f),
                Foil(side, 13.5f, .254f, -.674f, 2.131f, .057f)
            ];
            p.Loft(wing, (r, j) => r switch
            {
                4 or 7 => team, 5 => Cream, 8 => Blue, _ when j is 0 or 23 => Slate,
                _ when j is >= 8 and <= 15 => j == 8 ? Slate : Mist,
                _ => j >= 16 ? Mist : Pearl
            });
            for (int r = 1; r < wing.Length - 2; r++)
            {
                p.Rod(Blue, wing[r][8], wing[r + 1][8], .014f, 6);
                if (r is 3 or 5 or 7) p.Rod(Slate, wing[r][8], wing[r][12], .012f, 6);
            }
            g.Box(side > 0 ? Green : Red, new(-.216f, 2.132f, s * 13.476f), new(.226f, .092f, .045f));
            // Each nacelle rises into the high wing. A contrasting lip surrounds the dark inlet.
            var hub = Prop(side);
            Vector3[] Pod(float x, float y, float w, float h) => Section(x, y, w, h, hub.Z, .94f);
            p.Loft([Pod(-1.074f, 1.478f, .095f, .155f), Pod(.008f, 1.246f, .483f, .487f),
                Pod(1.317f, 1.074f, .654f, .683f), Pod(2.336f, 1.022f, .703f, .777f),
                Pod(3.322f, .912f, .664f, .69f), Pod(3.773f, .896f, .641f, .643f),
                Pod(4.285f, .881f, .576f, .594f), Pod(4.406f, .882f, .53f, .55f)],
                (r, j) => r == 5 ? team : r == 6 ? Seal : j is >= 8 and <= 15 ? Blue : Mist);
            p.Rod(Ink, hub - Vector3.Right * .301f, hub - Vector3.Right * .213f, .476f, 20);
            p.Rod(Alloy, hub - Vector3.Right * .244f, hub - Vector3.Right * .035f, .237f, 16);
            p.Rod(Bronze, new(1.607f, .721f, s * 5.436f), new(.793f, .61f, s * 5.722f), .167f, 14);
            p.Rod(Ink, new(.813f, .611f, s * 5.721f), new(.768f, .606f, s * 5.74f), .138f, 12);
            g.Box(Lamp, new(2.721f, 1.694f, s * 3.162f), new(.058f, .102f, .457f));
        }
    }
}
