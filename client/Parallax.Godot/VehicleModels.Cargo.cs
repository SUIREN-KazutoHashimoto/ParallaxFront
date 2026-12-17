using System.Runtime.CompilerServices;
using Godot;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    private enum CargoFit { Harness, Tray, Locker }
    private readonly record struct CargoLoad(CargoFit Fit, int Pack, int Roll, int Supply);
    private static readonly ConditionalWeakTable<Shader, CargoLibrary> CargoLibraries = new();
    private static readonly ConditionalWeakTable<Node3D, CargoJoint> CargoJoints = new();

    // All opaque parts of a load share one draw. Covers reuse the same geometry. Bounding the
    // cache matters in the editor, which can cycle through thousands of different combinations.
    private sealed class CargoLibrary
    {
        private const int Limit = 24;
        private readonly Dictionary<CargoLoad, Mesh> loads = [];
        private readonly Queue<CargoLoad> order = [];
        private readonly ShaderMaterial?[] finishes = new ShaderMaterial?[11];
        private static readonly Color[] Colours =
        [
            new("ffffff"), new("778059"), new("c4a672"), new("6e8696"), new("e3e4dd"),
            new("667650"), new("9e5540"), new("f2b636"), new("ed682a"), new("354f7a"), new("383f43")
        ];
        public Mesh? Lid;
        public StandardMaterial3D? Glazing;

        public Mesh Load(CargoLoad load)
        {
            if (loads.TryGetValue(load, out var mesh)) return mesh;
            // Eviction leaves meshes in use by live actors intact.
            if (order.Count == Limit) loads.Remove(order.Dequeue());
            mesh = new CargoArt().Build(load);
            order.Enqueue(load);
            return loads[load] = mesh;
        }

        public ShaderMaterial Finish(Shader shader, int cover)
        {
            if (finishes[cover] is { } shared) return shared;
            var material = new ShaderMaterial { Shader = shader };
            material.SetShaderParameter("cover", cover);
            material.SetShaderParameter("dye", Colours[cover]);
            return finishes[cover] = material;
        }
    }

    private sealed class CargoJoint(string socket, Transform3D local)
    {
        private Node3D? body;
        public void Follow(Node3D kit)
        {
            body ??= kit.GetParent()?.GetNodeOrNull<Node3D>(socket);
            if (body != null) kit.Transform = body.Transform * local;
        }
    }

    internal static void PoseCargoKit(Node3D kit)
    {
        if (CargoJoints.TryGetValue(kit, out var joint)) joint.Follow(kit);
    }

    // Local +Z is the pocket side of the bag, +Y runs from its base to the carry handle.
    // Air and underwater lockers lie on their backs under a rounded transparent lid.
    internal static Node3D CargoKit(string shape, int pack, int roll, int supply, int cover)
    {
        if (pack is < 1 or > 10) return new Node3D { Name = "CargoKit" };
        CargoFit fit = shape switch
        {
            "infantry" => CargoFit.Harness,
            "jet" or "vtol" or "sub" => CargoFit.Locker,
            _ => CargoFit.Tray
        };
        var load = new CargoLoad(fit, pack, Math.Clamp(roll, 0, 10), Math.Clamp(supply, 0, 10));
        var shader = GD.Load<Shader>("res://VehicleModels.Cargo.gdshader");
        var cache = CargoLibraries.GetOrCreateValue(shader);
        static Basis Lid(float pitch) => new Basis(Vector3.Back, pitch) * new Basis(Vector3.Right, -Mathf.Pi / 2);
        (Vector3 at, Basis basis, float scale, float far) = shape switch
        {
            "infantry" => (new Vector3(-.439f, .068f, 0), new Basis(Vector3.Back, Vector3.Up, Vector3.Left), 1f, 38),
            "tank" => (new Vector3(-2.773f, 1.666f, .904f), Basis.Identity, 1.68f, 73),
            "carrier" => (new Vector3(-.712f, 2.441f, .36f), Basis.Identity, 1.79f, 78),
            "boat" => (new Vector3(2.564f, 1.222f, 0), Basis.Identity, 1.35f, 73),
            "ship" => (new Vector3(9.21f, 2.98f, 0), new Basis(Vector3.Back, .10f), 3.22f, 152),
            "jet" => (new Vector3(.207f, 1.069f, .317f), Lid(.055f), 1.86f, 93),
            "vtol" => (new Vector3(-.803f, .387f, .177f), Lid(.056f), 1.04f, 52),
            "sub" => (new Vector3(-1.323f, .774f, .189f), Lid(.156f), 1.11f, 58),
            _ => (new Vector3(-1.538f, 1.716f, -.361f), Basis.Identity, 1.68f, 70)
        };
        var local = new Transform3D(basis.Scaled(Vector3.One * scale), at);
        var kit = new MeshInstance3D
        {
            Name = "CargoKit", Transform = local, Mesh = cache.Load(load),
            MaterialOverride = cache.Finish(shader, Math.Clamp(cover, 0, 10)),
            VisibilityRangeEnd = far, VisibilityRangeEndMargin = 2
        };
        if (fit == CargoFit.Locker)
        {
            cache.Lid ??= CargoArt.ClearLid();
            cache.Glazing ??= new StandardMaterial3D
            {
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = new(.31f, .43f, .49f, .23f),
                Roughness = .23f, Metallic = .13f, MetallicSpecular = .59f
            };
            kit.AddChild(new MeshInstance3D
            {
                Name = "WeatherCover", Mesh = cache.Lid, MaterialOverride = cache.Glazing,
                VisibilityRangeEnd = far, VisibilityRangeEndMargin = 2,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
        if (shape == "infantry") CargoJoints.Add(kit, new("Body", local));
        if (shape is "ship" or "boat" or "sub") CargoJoints.Add(kit, new("FloatingBody", local));
        return kit;
    }

    private sealed class CargoArt
    {
        private readonly Parts p = new();
        // Vertex alpha selects the finish. Keep the webbing, hardware and provisions
        // independent of the chosen pack cover. The final surface is always opaque.
        private static Color Textile(string rgb) => new(new Color(rgb), .88f);
        private static Color Shell(string rgb) => new(new Color(rgb), .74f);
        private static Color Enamel(string rgb) => new(new Color(rgb), .34f);
        private static readonly Color Strap = new("4646379e"), Stitch = new("b9aa8366"),
            Belt = new("292f309e"), RubberEdge = new("272b2a80"), Steel = new("a3a7a532"),
            Buckle = new("65696632"), Brass = new("bba26832"), Shadow = new("1b212218"),
            Cotton = new("e6dbbc"), Tape = new("bab393"), Orange = new("d65d31");
        private static readonly float[] Heights = [0, .149f, .211f, .188f, .191f, .166f,
            .169f, .167f, .172f, .213f, .184f];

        public Mesh Build(CargoLoad load)
        {
            float height = Heights[load.Pack];
            bool worn = load.Fit == CargoFit.Harness;
            if (worn) Harness(load.Roll != 0);
            else if (load.Fit == CargoFit.Tray) Tray(load.Supply != 0);
            else Locker();
            Pack(load.Pack, height, worn || load.Roll == 0);
            if (load.Roll != 0)
            {
                if (!worn)
                    foreach (int side in Sides)
                    {
                        var seat = new Vector3(.09f * side, height + .002f, 0);
                        p.Box(Belt, seat, new(.032f, .022f, .079f));
                        Band(Strap, seat + new Vector3(0, .004f, .033f),
                            seat + new Vector3(0, -.029f, .066f), .021f, .008f);
                    }
                // Roll more tightly when sharing the tray with an upright flask.
                // Keep the top roll behind the head, even when leaning into a steep ascent.
                Bedroll(load.Roll, worn ? new(0, .494f, -.184f) : new(0, height + .006f, 0),
                    !worn && load.Supply != 0);
            }
            if (load.Supply != 0) Provisions(load.Supply, new(.216f, .003f, -.012f));
            return p.Mesh();
        }

        private static Vector3[] Outline(Vector3 center, float x, float z, float radius, bool curved = false)
        {
            float r = Mathf.Min(radius, Mathf.Min(x, z) * .9f);
            if (curved)
            {
                float c = .293f * r;
                return [
                    center + new Vector3(-x + r, 0, -z), center + new Vector3(x - r, 0, -z),
                    center + new Vector3(x - c, 0, -z + c), center + new Vector3(x, 0, -z + r),
                    center + new Vector3(x, 0, z - r), center + new Vector3(x - c, 0, z - c),
                    center + new Vector3(x - r, 0, z), center + new Vector3(-x + r, 0, z),
                    center + new Vector3(-x + c, 0, z - c), center + new Vector3(-x, 0, z - r),
                    center + new Vector3(-x, 0, -z + r), center + new Vector3(-x + c, 0, -z + c)
                ];
            }
            return [
                center + new Vector3(-x + r, 0, -z), center + new Vector3(x - r, 0, -z),
                center + new Vector3(x, 0, -z + r), center + new Vector3(x, 0, z - r),
                center + new Vector3(x - r, 0, z), center + new Vector3(-x + r, 0, z),
                center + new Vector3(-x, 0, z - r), center + new Vector3(-x, 0, -z + r)
            ];
        }

        // Chamfered cases and stuffed cloth use the same construction, with different seams,
        // corner radii and normals. A darker lower panel beds the bag into the rack.
        private void Form(Color color, Vector3 center, Vector3 size, bool soft = true)
        {
            var h = size * .5f;
            float shoulder = soft ? .704f : .88f, taper = soft ? .84f : .956f;
            Vector3[] Ring(float y, float k) => Outline(center + Vector3.Up * (h.Y * y), h.X * k,
                h.Z * k, (soft ? .46f : .14f) * Mathf.Min(h.X, h.Z), soft);
            Vector3[][] rings = soft
                ? [Ring(-1, taper), Ring(-shoulder, .979f), Ring(.08f, 1), Ring(shoulder, .989f), Ring(1, taper)]
                : [Ring(-1, taper), Ring(-shoulder, 1), Ring(shoulder, 1), Ring(1, taper)];
            p.Loft(rings, (r, _) => r == 0 ? color.Darkened(.31f) : soft && r == 1 ? color.Darkened(.065f) : color, soft);
        }

        private void Band(Color color, Vector3 a, Vector3 b, float width, float depth)
        {
            var y = (b - a).Normalized();
            var x = y.Cross(Mathf.Abs(y.Z) < .92f ? Vector3.Back : Vector3.Up).Normalized();
            p.Box(color, (a + b) * .5f, new(width, a.DistanceTo(b) + .001f, depth), new(x, y, x.Cross(y)));
        }

        private void Clasp(Vector3 c, float width, Color web)
        {
            p.Box(Shadow, c, new(width * 1.29f, width, .007f));
            p.Box(Buckle, c + Vector3.Back * .004f, new(width * 1.14f, width * .86f, .006f));
            p.Box(web, c + Vector3.Back * .007f, new(width * .79f, width * .45f, .003f));
            p.Box(Steel, c + new Vector3(0, -.24f * width, .009f), new(width * .78f, .003f, .002f));
        }

        private void Harness(bool rolled)
        {
            // The existing pack's upper badge and team patch occupy the centre above the bag.
            p.Box(Shadow, new(0, .112f, -.074f), new(.198f, .161f, .056f));
            foreach (int s in Sides)
            {
                float x = s * .095f;
                Band(Belt, new(x, .061f, -.052f), new(x, .108f, -.184f), .024f, .012f);
                Band(Strap, new(x, .126f, -.061f), new(x, .219f, -.139f), .024f, .011f);
                Clasp(new(x, .186f, -.083f), .024f, Belt);
                if (!rolled) continue;
                Band(Strap, new(x, .4f, -.157f), new(x, .502f, -.165f), .019f, .009f);
                p.Box(Belt, new(x, .494f, -.186f), new(.026f, .019f, .084f));
            }
        }

        private void Tray(bool extra)
        {
            float w = extra ? .496f : .44f, x = extra ? .026f : 0;
            Form(Buckle, new(x, -.014f, 0), new(w, .024f, .214f), false);
            p.Box(Shadow, new(x, -.002f, 0), new(w - .019f, .007f, .195f));
            foreach (int s in Sides)
            {
                p.Box(RubberEdge, new(.139f * s, -.028f, 0), new(.056f, .022f, .171f));
                p.Box(Belt, new(x, .01f, .099f * s), new(w - .017f, .027f, .009f));
                Band(Strap, new(s * .191f, .011f, .093f), new(s * .089f, .031f, .049f), .017f, .007f);
                foreach (int e in Sides)
                {
                    float end = x + (w / 2 - .014f) * e;
                    p.Box(Buckle, new(end, .019f, .084f * s), new(.018f, .062f, .038f));
                    p.Box(Steel, new(end, .016f, .104f * s), new(.009f, .01f, .003f));
                }
            }
        }

        private static Vector3[] Window(float height, float w, float h) =>
            Outline(Vector3.Zero, w, h, .038f).Select(v => new Vector3(v.X + .029f, v.Z + .17f, height)).ToArray();

        public static Mesh ClearLid()
        {
            Parts pane = new();
            pane.Loft([Window(-.088f, .279f, .226f), Window(.094f, .263f, .218f),
                Window(.143f, .232f, .201f), Window(.154f, .184f, .15f)], (_, _) => Ivory);
            return pane.Mesh();
        }

        private void Locker()
        {
            // A single sealed stowage recess. The lid follows the slope of the deck.
            p.Loft([Window(-.153f, .213f, .18f), Window(-.11f, .293f, .24f),
                Window(-.079f, .289f, .238f)], (r, _) => r == 0 ? Graphite : RubberEdge, false);
            p.Box(Shadow, new(.029f, .17f, -.075f), new(.507f, .396f, .015f));
            var foot = Window(-.081f, .279f, .226f);
            var shoulder = Window(.094f, .263f, .218f);
            var seal = Window(.143f, .232f, .201f);
            for (int i = 0; i < seal.Length; i++)
                Band(Buckle, seal[i], seal[(i + 1) % seal.Length], .0055f, .004f);
            for (int i = 1; i < seal.Length; i += 2)
            {
                Vector3 Corner(Vector3[] ring) => (ring[i] + ring[(i + 1) % ring.Length]) * .5f;
                Band(Buckle, Corner(foot), Corner(shoulder), .008f, .007f);
                Band(Buckle, Corner(shoulder), Corner(seal), .008f, .007f);
            }
            foreach (int s in Sides)
            {
                p.Box(Alloy, new(.029f, .17f + s * .222f, -.071f), new(.483f, .012f, .029f));
                p.Box(Buckle, new(.029f + s * .28f, .17f, -.071f), new(.012f, .381f, .029f));
                foreach (int k in Sides)
                    p.Box(Steel, new(.029f + s * .28f, .17f + k * .106f, -.056f), new(.03f, .054f, .021f));
            }
        }

        private void Handle(float height, float span, Color web)
        {
            foreach (int s in Sides)
                Band(web, new(s * span, height - .005f, 0), new(s * (span - .012f), height + .018f, 0), .011f, .018f);
            p.Box(web, new(0, height + .019f, 0), new(2 * span - .012f, .011f, .019f));
            p.Box(RubberEdge, new(0, height + .019f, 0), new(1.29f * span, .015f, .022f));
        }

        private void Zip(Vector3 at, float width)
        {
            p.Box(Shadow, at, new(width, .008f, .004f));
            p.Box(Buckle, at + Vector3.Back * .002f, new(width * .94f, .003f, .002f));
            for (int i = 0; i < 13; i++)
            {
                var c = at + new Vector3(width * (i - 6) * .071f, 0, .0032f);
                p.Quad(Steel, c + new Vector3(-.001f, -.0017f, 0), c + new Vector3(.001f, -.0017f, 0),
                    c + new Vector3(.001f, .0017f, 0), c + new Vector3(-.001f, .0017f, 0), Vector3.Back);
            }
            var pull = at + new Vector3(-.29f * width, 0, .004f);
            p.Box(Steel, pull, new(.013f, .009f, .006f));
            Band(Brass, pull, pull + new Vector3(.009f, -.019f, .007f), .006f, .003f);
        }

        private void Patch(Vector3 at, float scale)
        {
            // A stitched heart identifies the care bag and its miniature companion.
            p.Box(Cotton, at, new Vector3(.061f, .047f, .005f) * scale);
            foreach (int s in Sides)
            {
                Vector3 At(float x, float y) => at + new Vector3(x * s, y, .004f) * scale;
                Band(Orange, At(0, -.014f), At(.018f, .006f), .007f * scale, .003f * scale);
                Band(Orange, At(.018f, .006f), At(.011f, .014f), .007f * scale, .003f * scale);
                Band(Orange, At(.011f, .014f), At(0, .006f), .007f * scale, .003f * scale);
            }
        }

        private void Pack(int id, float h, bool handle)
        {
            void Bag(Color cloth, float w, float d) => Form(cloth, new(0, h / 2, 0), new(w, h, d));
            void Pocket(Color cloth, float w, float d)
            {
                Form(cloth.Darkened(.19f), new(0, h * .424f, d), new(w, h * .57f, .036f));
                Zip(new(0, h * .57f, d + .019f), w * .81f);
            }
            void Bind(float x, float z, Color web)
            {
                p.Box(web, new(x, h * .48f, z), new(.021f, h * .83f, .008f));
                foreach (int side in Sides)
                    p.Box(Stitch, new(x + .0078f * side, h * .48f, z + .004f), new(.0008f, h * .79f, .0008f));
                Band(web, new(x, h * .886f, z), new(x, h + .002f, z * .66f), .021f, .006f);
                p.Box(web, new(x, h + .002f, -.004f), new(.021f, .006f, z * 1.45f));
                Clasp(new(x, h * .55f, z + .005f), .023f, web);
            }

            switch (id)
            {
                case 1: // Small satchel, piped flap and a central leather tab.
                    var leather = Textile("936849");
                    Bag(leather, .229f, .108f);
                    Pocket(leather, .181f, .059f);
                    Form(leather, new(0, .111f, .072f), new(.208f, .061f, .027f));
                    p.Box(Stitch, new(0, .088f, .085f), new(.174f, .003f, .003f));
                    p.Box(Strap, new(0, .073f, .088f), new(.028f, .086f, .007f));
                    Clasp(new(0, .058f, .091f), .026f, Belt);
                    break;
                case 2: // Expedition pack with gusseted pockets and a floating flap.
                case 9: // Slim climbing pack with a criss-cross elastic cord.
                    bool climb = id == 9;
                    Color nylon = Textile(climb ? "b7562f" : "667454");
                    float span = climb ? .093f : .113f;
                    Bag(nylon, 2 * span, .142f);
                    Pocket(nylon, span * 1.53f, .077f);
                    Form(nylon.Lightened(.08f), new(0, h - .028f, .011f), new(2 * span + .016f, .058f, .162f));
                    Zip(new(0, h - .032f, .093f), span * 1.49f);
                    foreach (int s in Sides)
                    {
                        float x = s * (span + .012f);
                        Form(nylon.Darkened(.24f), new(x, .084f, -.006f), new(.049f, .131f, .105f));
                        p.Box(Belt, new(x, .116f, -.006f), new(.053f, .016f, .108f));
                        if (!climb) Bind(.097f * s, .089f, Strap);
                        else
                        {
                            for (int i = 0; i < 3; i++)
                            {
                                float y = .036f + .037f * i;
                                Band(Tape, new(.061f * s, y, .098f), new(-.061f * s, y + .037f, .098f), .005f, .004f);
                                p.Box(Belt, new(.063f * s, y, .096f), new(.016f, .01f, .008f));
                            }
                        }
                    }
                    break;
                case 3:
                case 6:
                case 10:
                    Case(id, h);
                    break;
                case 4: // Folded neck, taped bottom and two side closures.
                    Color dry = Shell("3f8586");
                    Form(dry, new(0, .083f, 0), new(.268f, .164f, .134f));
                    Form(RubberEdge, new(0, .025f, 0), new(.271f, .04f, .136f));
                    for (int i = 0; i < 3; i++)
                        Form(i == 2 ? Belt : dry, new(0, .154f + i * .014f, .009f + i * .008f),
                            new(.237f + .008f * i, .019f, .089f - .022f * i));
                    foreach (int s in Sides)
                    {
                        Band(Belt, new(s * .118f, .179f, .036f), new(.111f * s, .044f, .067f), .018f, .011f);
                        Clasp(new(.11f * s, .102f, .062f), .022f, Strap);
                    }
                    p.Box(Cotton, new(0, .083f, .068f), new(.079f, .012f, .003f));
                    break;
                case 5: // Canvas tote with a deep outside pocket and a pair of webbing handles.
                    Color flax = Textile("c1a67a");
                    Bag(flax, .29f, .133f);
                    Form(flax.Darkened(.15f), new(0, .065f, .068f), new(.145f, .092f, .029f));
                    p.Box(Tape, new(0, .112f, .084f), new(.127f, .007f, .005f));
                    foreach (int s in Sides)
                    {
                        float x = .093f * s;
                        Bind(x, .071f, Strap);
                        Band(Strap, new(x, .132f, .073f), new(.06f * s, .15f, .086f), .014f, .007f);
                        p.Box(Brass, new(x, .101f, .076f), new(.007f, .007f, .003f));
                    }
                    p.Box(Strap, new(0, .149f, .086f), new(.127f, .014f, .008f));
                    break;
                case 7: // Open weave and a recessed cloth liner.
                    Color cane = Shell("bc965c");
                    Form(Textile("806248"), new(0, .073f, 0), new(.267f, .145f, .122f));
                    foreach (int side in Sides)
                    {
                        for (int i = 0; i < 8; i++)
                            p.Box(cane, new(-.1295f + .037f * i, .083f, .067f * side), new(.017f, .149f, .007f));
                        for (int i = 0; i < 4; i++)
                            p.Box(cane.Darkened(.18f), new(.141f * side, .083f, -.051f + .034f * i),
                                new(.008f, .15f, .021f));
                    }
                    for (int i = 0; i < 6; i++)
                        Form(i is 0 or 5 ? Belt : cane, new(0, .009f + i * .0298f, 0), new(.296f, .018f, .15f), false);
                    break;
                case 8:
                    Color red = Textile("cf552c");
                    Bag(red, .251f, .138f);
                    Pocket(red, .177f, .079f);
                    Patch(new(0, .068f, .099f), 1.14f);
                    foreach (int s in Sides)
                    {
                        Bind(.103f * s, .068f, Belt);
                        p.Box(Cotton, new(s * .055f, .132f, .071f), new(.073f, .016f, .005f));
                    }
                    break;
            }
            if (handle) Handle(h, .067f, id is 3 or 6 or 10 ? Buckle : Strap);
        }

        private void Case(int id, float h)
        {
            bool cooler = id == 6, trunk = id == 10;
            float w = trunk ? .302f : cooler ? .276f : .242f;
            float d = trunk ? .148f : cooler ? .14f : .123f;
            Color body = Shell(trunk ? "687460" : cooler ? "5584a1" : "927451");
            Form(body, new(0, h * .42f, 0), new(w, h * .84f, d), false);
            Form(RubberEdge, new(0, h - .043f, 0), new(w + .006f, .013f, d + .006f), false);
            Form(cooler ? Enamel("e8e7d9") : body.Lightened(.1f), new(0, h - .019f, 0),
                new(w + .008f, .038f, d + .009f), false);
            if (cooler)
            {
                for (int i = 0; i < 4; i++)
                    p.Box(Ivory, new(0, .042f + .015f * i, d / 2), new(.199f, .006f, .008f));
            }
            else
            {
                int bars = trunk ? 7 : 3;
                for (int i = 0; i < bars; i++)
                    p.Box(body.Darkened(.19f), new(.024f * (i - bars / 2), .072f, d / 2), new(.014f, .103f, .013f));
                foreach (int s in Sides)
                foreach (int e in Sides)
                    p.Box(trunk ? RubberEdge : Buckle, new(s * (w / 2 - .012f), .025f, e * (d / 2 - .011f)),
                        new(.028f, .041f, .031f));
            }
            foreach (int s in Sides)
            {
                var at = new Vector3(.369f * w * s, h - .041f, d / 2 + .007f);
                p.Box(Belt, at, new(.026f, .064f, .013f));
                Clasp(at + Vector3.Back * .007f, .022f, cooler ? Ivory : Steel);
            }
            p.Box(Cotton, new(0, .068f, d / 2 + .009f), new(.061f, .035f, .005f));
            for (int i = 0; i < 3; i++)
                p.Box(Buckle, new(-.003f * i, .061f + .007f * i, d / 2 + .012f), new(.045f - .006f * i, .003f, .002f));
        }

        private void Bedroll(int id, Vector3 foot, bool compact)
        {
            if (id is 3 or 5 or 6 or 9)
            {
                int count = id == 6 ? 5 : 3;
                float thick = id == 6 ? .019f : id == 9 ? .034f : .026f;
                Color fold = new(id switch { 3 => "6289a2", 5 => "988654", 6 => "d6b057", _ => "ece6d8" });
                for (int i = 0; i < count; i++)
                {
                    Color tint = i % 2 == 0 ? fold : id == 9 ? new("96bcb9") : fold.Darkened(.22f);
                    Form(tint, foot + new Vector3((i % 2) * .008f, thick * (i + .5f), 0),
                        new(id == 9 ? .296f : compact ? .306f : .388f, thick, .108f), id != 6);
                }
                foreach (int side in Sides)
                {
                    float x = side * (id == 9 ? .082f : .113f);
                    p.Box(id == 9 ? Tape : Belt, foot + new Vector3(x, thick * count / 2, 0),
                        new(.022f, thick * count + .005f, .113f));
                    Clasp(foot + new Vector3(x, thick * count * .58f, .057f), .02f, Strap);
                }
                return;
            }

            float r = id switch { 4 => .067f, 7 => .039f, 10 => .064f, 2 => .045f, _ => .055f };
            float half = id == 10 ? .209f : id == 4 ? .164f : .187f;
            if (compact) half = id == 4 ? .142f : .155f;
            Color fabric = id switch
            {
                2 => Steel, 4 => new("577978"), 7 => new("363943"), 8 => Enamel("ef7b35"),
                10 => new("627443"), _ => new("a2816a")
            };
            Vector3 At(float t) => foot + new Vector3(half * t, r, 0);
            Vector3[] Loop(float t, float radius) => Enumerable.Range(0, 14)
                .Select(i => At(t) + Vector3.Up.Rotated(Vector3.Right, Mathf.Tau * i / 14) * (radius * r)).ToArray();
            float tip = id == 10 ? .48f : id == 4 ? .66f : .94f;
            float pinch = id is 4 or 10 ? .86f : .98f;
            p.Loft([Loop(-1, tip), Loop(-.88f, 1), Loop(-.56f, pinch), Loop(0, 1),
                Loop(.56f, pinch), Loop(.88f, 1), Loop(1, tip)],
                (i, j) => i is 0 or 5 ? fabric.Darkened(.21f) : id == 8 && j % 3 == 1 ? Ivory : fabric);
            foreach (int s in Sides)
            {
                p.Rod(Belt, At(.48f * s), At(.64f * s), (pinch + .055f) * r, 14);
                Clasp(At(.56f * s) + Vector3.Back * (pinch + .052f) * r, .019f, Strap);
                if (id is 1 or 2 or 7)
                {
                    // Rolled ends expose separate layers of lining, foam and fabric.
                    p.Rod(id == 1 ? Cotton : Belt, At(s), At(1.009f * s), r * .797f, 14);
                    p.Rod(fabric, At(1.009f * s), At(1.017f * s), r * .681f, 14);
                    p.Rod(id == 1 ? Tape : RubberEdge, At(1.017f * s), At(1.026f * s), r * .32f);
                }
                else
                {
                    p.Rod(Strap, At(.99f * s), At(1.022f * s), r * (tip - .04f), 12);
                    p.Rod(fabric.Darkened(.19f), At(1.022f * s), At(1.031f * s), r * (tip - .14f), 12);
                    Band(Belt, At(1.037f * s) - Vector3.Up * .25f * r,
                        At(1.037f * s) + Vector3.Up * .25f * r, .011f, .004f);
                }
            }
            if (id == 8) p.Rod(Belt, At(0) + Vector3.Back * .049f, At(0) + Vector3.Back * .063f, .014f);
            if (id == 10) Zip(At(0) + Vector3.Back * r, .152f);
            if (id is 1 or 4)
            {
                var label = At(.19f) + Vector3.Back * (.987f * r);
                p.Box(Cotton, label, new(.049f, .021f, .005f));
                p.Box(Strap, label + new Vector3(-.011f, 0, .003f), new(.016f, .013f, .002f));
                p.Box(Orange, label + new Vector3(.009f, 0, .003f), new(.017f, .005f, .002f));
            }
        }

        private void Provisions(int id, Vector3 foot)
        {
            void Can(Color tint, float low, float high, float radius) =>
                p.Rod(tint, foot + Vector3.Up * low, foot + Vector3.Up * high, radius, 14);
            Vector3 At(float h, float z = 0) => foot + new Vector3(0, h, z);
            Color pouch = new("7d7957");
            Form(Belt, At(.031f), new(.098f, .062f, .094f));
            p.Box(Strap, foot + new Vector3(-.033f, .025f, -.051f), new(.142f, .028f, .018f));
            Band(Belt, foot + new Vector3(-.149f, .044f, -.045f), foot + new Vector3(-.04f, .04f, -.043f), .031f, .019f);
            switch (id)
            {
                case 1:
                case 2:
                    bool flask = id == 2;
                    Can(flask ? Steel : Enamel("607865"), .038f, .152f, .039f);
                    Can(flask ? Belt : Strap, .079f, .105f, .04f);
                    Can(flask ? Buckle : Steel, .152f, .16f, .036f);
                    Can(flask ? Steel : Enamel("497b6c"), .16f, .173f, flask ? .036f : .024f);
                    Can(flask ? Enamel("465757") : RubberEdge, .173f, flask ? .202f : .186f, flask ? .036f : .028f);
                    break;
                case 3:
                    Can(Enamel("b9412e"), .043f, .14f, .034f);
                    Can(Ivory, .079f, .096f, .035f);
                    Can(Steel, .14f, .146f, .033f);
                    p.Box(Buckle, At(.147f), new(.011f, .003f, .026f));
                    break;
                case 4:
                    Form(Enamel("6998ae"), At(.103f), new(.09f, .134f, .064f));
                    p.Box(Ivory, At(.158f), new(.093f, .009f, .054f));
                    Can(Buckle, .165f, .19f, .014f);
                    Can(Enamel("40738c"), .184f, .197f, .019f);
                    break;
                case 5:
                    for (int i = 0; i < 2; i++)
                    {
                        Form(Enamel(i == 0 ? "535946" : "97563a"), At(.066f + i * .04f), new(.093f, .039f, .093f), false);
                        Form(Ivory, At(.086f + i * .04f), new(.094f, .007f, .094f), false);
                    }
                    p.Box(Belt, At(.089f), new(.019f, .087f, .098f));
                    break;
                case 6:
                case 9:
                    bool bar = id == 9;
                    Form(bar ? Enamel("85523c") : pouch, At(.105f), new(bar ? .061f : .092f, .118f, .041f), false);
                    p.Box(bar ? Brass : Tape, At(.159f), new(bar ? .063f : .094f, .014f, .045f));
                    p.Box(Cotton, At(.107f, .022f), new(.049f, .043f, .004f));
                    p.Box(bar ? Orange : Belt, At(.116f, .025f), new(.035f, .008f, .003f));
                    for (int i = 0; i < 3; i++)
                        p.Box(Buckle, At(.092f + i * .005f, .025f), new(.022f + .005f * i, .002f, .002f));
                    for (int i = -3; i <= 3; i++)
                        p.Box(Buckle, At(.161f, .023f) + Vector3.Right * (.008f * i), new(.001f, .009f, .002f));
                    break;
                case 7:
                    Form(pouch, At(.073f), new(.101f, .072f, .091f));
                    for (int i = 0; i < 3; i++)
                    {
                        var fruit = At(.113f + .025f * (i % 2)) + new Vector3(.024f * (i - 1), 0, i == 1 ? -.014f : .011f);
                        Form(i == 1 ? new("aac54f") : new("ca5234"), fruit, Vector3.One * .047f);
                        p.Rod(Strap, fruit + .02f * Vector3.Up, fruit + new Vector3(.004f, .031f, 0), .0027f, 5);
                    }
                    p.Box(Strap, At(.096f), new(.105f, .012f, .096f));
                    break;
                case 8:
                    Form(Orange, At(.091f), new(.096f, .109f, .074f));
                    Zip(At(.126f, .038f), .079f);
                    Patch(At(.09f, .038f), .93f);
                    break;
                case 10:
                    Can(Enamel("376751"), .045f, .134f, .041f);
                    Can(Brass, .127f, .133f, .043f);
                    Can(Enamel("28473d"), .133f, .149f, .042f);
                    Can(Brass, .149f, .152f, .041f);
                    p.Box(Tape, At(.094f, .041f), new(.021f, .049f, .004f));
                    Band(Strap, At(.081f, .044f) - Vector3.Right * .005f,
                        At(.107f, .044f) + Vector3.Right * .005f, .007f, .003f);
                    break;
            }
            p.Box(Strap, At(.055f, .045f), new(.093f, .017f, .009f));
            Clasp(At(.055f, .051f), .018f, Belt);
        }
    }
}
