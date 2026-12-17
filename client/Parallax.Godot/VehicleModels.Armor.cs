using Godot;
using System.Runtime.CompilerServices;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    internal const float TankHalfWheelbase = 2.1f, TankHalfTrack = 1.36f;
    internal const float CarrierHalfWheelbase = 2.25f, CarrierHalfTrack = 1.17f;

    // Each pose comes from the projected movement segment, including when seeking backwards.
    internal static Node3D Armor(bool tracked, Color team, Archipelago terrain, ShaderMaterial paint, ShaderMaterial glass)
        => ArmorArt.Create(tracked, team, terrain.Grain, paint, glass);

    internal static void RollArmor(Node3D model, bool tracked, float distance, float turn, Vector4 stroke)
        => ArmorArt.Pose(model, tracked, distance, turn, stroke);

    private static class ArmorArt
    {
        private static readonly Color Moss = new("686f53"), Lichen = new("969577"), Bark = new("504c3d"),
            Pine = new("414a3b"), Iron = new("55554e"), Coal = new("20211e"), Ash = new("908c78"),
            Hide = new("887453"), Webbing = new("464432"), Rust = new("826a50"), Enamel = new("d9d9be");

        // Cache only immutable artwork. Every actor owns the buffers and material for its contact patch.
        private sealed record Kit(Mesh Shell, Mesh Glass, Mesh Wheels, Mesh? Shoes, Mesh Far,
            PlaneMesh Patch, ShaderMaterial RubberFinish);
        private static readonly ConditionalWeakTable<Texture2D, Dictionary<(bool, Color), Kit>> Cache = new();

        private static Kit Build(bool tracked, Color team, Texture2D grain)
        {
            Parts shell = new(), windows = new(), far = new();
            if (tracked) Tank(shell, windows, team);
            else Carrier(shell, windows, team);
            Distant(far, tracked, team);
            var finish = new ShaderMaterial { Shader = GD.Load<Shader>("res://Brushwork.gdshader") };
            finish.SetShaderParameter("grain", grain);
            finish.SetShaderParameter("wheels", true);
            finish.SetShaderParameter("field_detail", true);
            return new(shell.Mesh(), windows.Mesh(), WheelMesh(tracked), tracked ? Shoe() : null, far.Mesh(),
                new() { Size = new(6, 3.6f), SubdivideWidth = 15, SubdivideDepth = 9 }, finish);
        }

        internal static Node3D Create(bool tracked, Color team, Texture2D grain, ShaderMaterial paint, ShaderMaterial glass)
        {
            var kits = Cache.GetOrCreateValue(grain);
            if (!kits.TryGetValue((tracked, team), out var kit))
                kits[(tracked, team)] = kit = Build(tracked, team, grain);
            var root = new Node3D { Name = tracked ? "ExerciseTank" : "ExerciseCarrier" };
            var box = kit.Shell.GetAabb().Grow(.82f);
            const float transition = 193;
            void Gear(string name, Mesh mesh, int count)
            {
                var instances = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh,
                    InstanceCount = count, CustomAabb = box
                };
                root.AddChild(new MultiMeshInstance3D
                {
                    Name = name, Multimesh = instances, MaterialOverride = kit.RubberFinish,
                    CustomAabb = box, VisibilityRangeEnd = transition
                });
            }
            Gear("RunningGear", kit.Wheels, tracked ? 16 : 8);
            if (kit.Shoes != null) Gear("Treads", kit.Shoes, 2 * Links);
            root.AddChild(new MeshInstance3D
            {
                Name = "Body", Mesh = kit.Shell, MaterialOverride = paint,
                CustomAabb = box, VisibilityRangeEnd = transition
            });
            root.AddChild(new MeshInstance3D
            {
                Name = "Glass", Mesh = kit.Glass, MaterialOverride = glass,
                CustomAabb = box, VisibilityRangeEnd = transition
            });
            root.AddChild(new MeshInstance3D
            {
                Name = "DistantHull", Mesh = kit.Far, MaterialOverride = paint,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = box, VisibilityRangeBegin = transition
            });
            float x = tracked ? TankHalfWheelbase : CarrierHalfWheelbase;
            float z = tracked ? TankHalfTrack : CarrierHalfTrack;
            root.AddChild(new MeshInstance3D
            {
                Name = "Contact", Mesh = kit.Patch, Scale = new(x / HalfWheelbase, 1, z / HalfTrack),
                MaterialOverride = new ShaderMaterial
                {
                    Shader = GD.Load<Shader>("res://VehicleContact.gdshader"), RenderPriority = 2
                },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = 76, ExtraCullMargin = .5f
            });
            Pose(root, tracked, 0, 0, Vector4.Zero);
            return root;
        }

        // The belt follows a continuous loop with a raised wheel at either end. One half runs
        // from the middle of the upper stretch to the middle of the contact area.
        private const float EndX = 2.81f, Lift = .26f, RollerY = .444f, Bend = .397f;
        private const int Links = 72;
        private static readonly float Incline = Mathf.Atan2(Lift, EndX - TankHalfWheelbase);
        private static readonly float Ramp = new Vector2(EndX - TankHalfWheelbase, Lift).Length();
        private static readonly float HalfLoop = EndX + Bend * Mathf.Pi + Ramp + TankHalfWheelbase;
        private static readonly float Pitch = 2 * HalfLoop / Links;

        private static (float X, float Y, float Angle) Belt(float along)
        {
            if (along < EndX) return (along, RollerY + Lift + Bend, 0);
            along -= EndX;
            float angle = along / Bend;
            if (angle < Mathf.Pi - Incline)
                return (EndX + Bend * Mathf.Sin(angle), RollerY + Lift + Bend * Mathf.Cos(angle), -angle);
            along -= Bend * (Mathf.Pi - Incline);
            if (along < Ramp)
                return (EndX + Bend * Mathf.Sin(Incline) - along * Mathf.Cos(Incline),
                    RollerY + Lift - Bend * Mathf.Cos(Incline) - along * Mathf.Sin(Incline), Incline - Mathf.Pi);
            along -= Ramp;
            angle = Incline - along / Bend;
            if (angle > 0) return (TankHalfWheelbase + Bend * Mathf.Sin(angle),
                RollerY - Bend * Mathf.Cos(angle), angle - Mathf.Pi);
            return (TankHalfWheelbase + Incline * Bend - along, RollerY - Bend, -Mathf.Pi);
        }

        private static void Treads(MultiMesh mesh, float distance, float turn, Vector4 stroke)
        {
            // One packed row-major upload for both loops. Their phases coincide at either
            // boundary of a map cell so that a stopped model and a replay freeze identically.
            Span<float> buffer = stackalloc float[Links * 2 * 12];
            int j = 0;
            foreach (int side in Sides)
            {
                int i = side < 0 ? 0 : 2;
                float offset = Mathf.PosMod(distance * Mathf.Round(Archipelago.Spacing / Pitch) /
                    Archipelago.Spacing + side * turn * 3, 1);
                for (int link = 0; link < Links; link++)
                {
                    float arc = (link + offset) * Pitch;
                    bool rear = arc >= HalfLoop;
                    var (x, y, angle) = Belt(rear ? 2 * HalfLoop - arc : arc);
                    if (rear) { x = -x; angle = -angle; }
                    float a = Mathf.Clamp(.5f + x / (2 * TankHalfWheelbase), 0, 1);
                    y += Mathf.Lerp(stroke[i], stroke[i + 1], a);
                    float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
                    buffer[j++] = c; buffer[j++] = -s; buffer[j++] = 0; buffer[j++] = x;
                    buffer[j++] = s; buffer[j++] = c; buffer[j++] = 0; buffer[j++] = y;
                    buffer[j++] = 0; buffer[j++] = 0; buffer[j++] = 1; buffer[j++] = TankHalfTrack * side;
                }
            }
            RenderingServer.MultimeshSetBuffer(mesh.GetRid(), buffer);
        }

        internal static void Pose(Node3D model, bool tracked, float distance, float turn, Vector4 stroke)
        {
            var wheels = model.GetChild<MultiMeshInstance3D>(0).Multimesh;
            if (tracked) Treads(model.GetChild<MultiMeshInstance3D>(1).Multimesh, distance, turn, stroke);
            int index = 0;
            foreach (int side in Sides)
            {
                int i = side < 0 ? 0 : 2;
                float spin = -Mathf.Tau * (tracked ? 7 : 5) * distance / Archipelago.Spacing;
                var roll = new Basis(Vector3.Back, spin - side * turn * (tracked ? 1.52f : .88f));
                if (side < 0) roll *= new Basis(Vector3.Up, Mathf.Pi);
                for (int axle = 0; axle < (tracked ? 8 : 4); axle++)
                {
                    float span = tracked ? TankHalfWheelbase : CarrierHalfWheelbase;
                    float t = tracked ? Mathf.Clamp((axle - 1) / 5f, 0, 1) : axle / 3f;
                    float x = Mathf.Lerp(-span, span, t);
                    float y = (tracked ? RollerY : .519f) + Mathf.Lerp(stroke[i], stroke[i + 1], t);
                    if (tracked && (axle is 0 or 7)) { x = axle == 0 ? -EndX : EndX; y += Lift; }
                    var steering = tracked || axle < 2 ? Basis.Identity :
                        new Basis(Vector3.Up, turn * (axle == 2 ? .14f : .29f));
                    wheels.SetInstanceTransform(index++, new(steering * roll,
                        new(x, y, side * (tracked ? TankHalfTrack : CarrierHalfTrack))));
                }
            }
            var patch = (ShaderMaterial)model.GetChild<MeshInstance3D>(tracked ? 5 : 4).MaterialOverride;
            patch.SetShaderParameter("stroke", stroke);
            patch.SetShaderParameter("centre", stroke.Dot(Vector4.One) * .25f);
        }

        private static Mesh Shoe()
        {
            Parts p = new();
            p.Box(Iron, Vector3.Zero, new(Pitch * .984f, .067f, .623f));
            p.Box(Coal, new(0, .036f, 0), new(Pitch * .79f, .026f, .493f));
            p.Box(Ash, new(.054f, .036f, 0), new(.027f, .022f, .653f));
            return p.Mesh();
        }

        private static Mesh WheelMesh(bool tracked)
        {
            Parts p = new();
            int sides = tracked ? 20 : 24;
            Vector3[] Ring(float radius, float depth) => Enumerable.Range(0, sides).Select(i =>
            {
                float a = Mathf.Tau * i / sides;
                return new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, depth);
            }).ToArray();
            float outer = tracked ? .363f : .498f;
            float rim = tracked ? .29f : .286f;
            float w = tracked ? .226f : .207f;
            p.Loft([Ring(outer - .048f, -w), Ring(outer, -.81f * w), Ring(outer, .78f * w),
                Ring(outer - .042f, w), Ring(rim, w + .006f), Ring(rim - .018f, w + .022f),
                Ring(rim - .05f, w + .011f), Ring(.19f, w - .03f), Ring(.115f, w + .029f)],
                (r, _) => r switch { < 4 => Rubber, 4 => Iron, 5 => Lichen, 6 => Pine, _ => Moss }, false);
            p.Rod(Pine, new(0, 0, w), new(0, 0, w + .048f), .114f, 14);
            p.Rod(Moss, new(0, 0, w + .047f), new(0, 0, w + .068f), .093f, 12);
            for (int i = 0; i < 8; i++)
            {
                var frame = new Basis(Vector3.Back, i * Mathf.Tau / 8);
                p.Box(Coal, frame * new Vector3(.2f, 0, w - .016f), new(.031f, .070f, .011f), frame);
                p.Box(Ash, frame * new Vector3(.134f, 0, w + .03f), new(.029f, .026f, .026f), frame);
            }
            if (!tracked)
            {
                for (int i = 0; i < 32; i++)
                {
                    var frame = new Basis(Vector3.Back, i * Mathf.Tau / 32);
                    float sign = (i & 1) == 0 ? 1 : -1;
                    p.Box(new Color("34342e"), frame * new Vector3(.501f, 0, .015f * sign),
                        new(.045f, .076f, .375f), frame * new Basis(Vector3.Right, .145f * sign));
                }
            }
            return p.Mesh();
        }

        // Horizontal contour with individually raked corners, swept from the floor up.
        private static Vector3[] DeckRing(float rear, float front, float width, float y, float aft, float bow) =>
        [
            new(rear, y, -width + aft), new(rear + aft, y, -width), new(front - bow, y, -width),
            new(front, y, -width + bow), new(front, y, width - bow), new(front - bow, y, width),
            new(rear + aft, y, width), new(rear, y, width - aft)
        ];

        // Bedding rolls, contrasting straps, scuffed corners and latches break up the hard silhouettes.
        private static void Luggage(Parts p, Vector3 at, float length, bool round)
        {
            var dx = Vector3.Right * length * .5f;
            if (round)
            {
                p.Rod(Hide, at - dx, at + dx, .164f, 14);
                p.Rod(Webbing, at - dx - Vector3.Right * .012f, at + dx + Vector3.Right * .012f, .135f, 14);
                p.Rod(Hide, at - dx - Vector3.Right * .022f, at + dx + Vector3.Right * .022f, .104f, 14);
            }
            else
            {
                p.Box(Pine, at, new(length, .308f, .34f));
                p.Box(Lichen, at + Vector3.Up * .14f, new(length + .02f, .055f, .37f));
            }
            foreach (int s in Sides)
            {
                var band = at + dx * (.64f * s);
                if (round) p.Rod(Webbing, band - Vector3.Right * .028f, band + Vector3.Right * .028f, .171f, 14);
                else p.Box(Webbing, band, new(.047f, .35f, .382f));
                p.Box(Ash, band + Vector3.Up * .178f, new(.075f, .018f, .083f));
            }
        }

        private static void Lid(Parts p, Vector3 basePoint, float r)
        {
            p.Rod(Graphite, basePoint, basePoint + Vector3.Up * .061f, r, 20);
            p.Rod(Moss, basePoint + Vector3.Up * .057f, basePoint + Vector3.Up * .108f, r - .032f, 20);
            p.Box(Pine, basePoint + new Vector3(-.81f * r, .109f, 0), new(.115f, .074f, .295f));
            p.Box(Iron, basePoint + new Vector3(.55f * r, .124f, 0), new(.044f, .039f, .176f));
        }

        private static void Lights(Parts p, Parts g, Vector3 at, bool rear)
        {
            float end = rear ? -1 : 1;
            p.Box(Graphite, at, new(.12f, .212f, .392f));
            g.Box(rear ? Red : Lamp, at + Vector3.Right * (.067f * end), new(.024f, .133f, .289f));
            g.Box(Amber, at + new Vector3(end * .069f, 0, Mathf.Sign(at.Z) * .14f), new(.024f, .139f, .069f));
            foreach (int i in Sides)
                p.Box(Pine, at + new Vector3(end * .085f, 0, .077f * i), new(.022f, .21f, .016f));
        }

        // Matching rally stripes and angular patches across the sloped front surface.
        private static void Livery(Parts p, Color team, Vector2 bottom, Vector2 top)
        {
            Vector3 At(float t, float z)
            {
                var xy = bottom.Lerp(top, t);
                return new(xy.X, xy.Y + .006f, z);
            }
            void Band(Color tint, float z0, float z1, float skew, float height = 1)
            {
                p.Quad(tint, At(0, z0), At(0, z1), At(height, z1 + skew),
                    At(height, z0 + skew), Vector3.Up);
            }
            Band(team, .445f, .798f, -.202f);
            Band(Enamel, .342f, .399f, -.202f);
            Band(Moss, -.957f, -.386f, .29f, .58f);
            Band(Bark, -.376f, -.151f, .283f, .58f);
            p.Quad(Olive, At(.58f, -.236f), At(.58f, .132f), At(1, -.108f), At(1, -.475f), Vector3.Up);
            p.Quad(Pine, At(.58f, -.723f), At(.58f, -.256f), At(1, -.509f), At(1, -.77f), Vector3.Up);
        }

        private static void Tank(Parts p, Parts g, Color team)
        {
            p.Loft([DeckRing(-3.09f, 2.5f, .91f, .4f, .1f, .27f),
                DeckRing(-3.26f, 3.33f, 1.12f, 1.06f, .14f, .24f),
                DeckRing(-3.32f, 3.4f, 1.59f, 1.19f, .14f, .35f),
                DeckRing(-3.28f, 2.03f, 1.49f, 1.54f, .22f, .28f)],
                (r, i) => r == 0 ? Pine : r == 1 ? Graphite : i == 3 ? Lichen : Moss, false);
            Livery(p, team, new(3.4f, 1.19f), new(2.03f, 1.54f));
            p.Box(Pine, new(-2.49f, 1.554f, 0), new(1.37f, .053f, 2.5f));
            for (int i = 0; i < 11; i++)
                p.Box(Iron, new(-3.09f + i * .118f, 1.599f, 0), new(.079f, .048f, 2.22f));
            p.Box(Moss, new(-2.46f, 1.62f, 0), new(1.31f, .033f, .113f));
            p.Rod(Graphite, new(-.32f, 1.49f, 0), new(-.32f, 1.681f, 0), 1.143f, 24);
            p.Loft([DeckRing(-2.08f, 1.48f, 1.27f, 1.64f, .22f, .55f),
                DeckRing(-2.23f, 1.73f, 1.431f, 1.93f, .27f, .7f),
                DeckRing(-2.16f, 1.48f, 1.349f, 2.19f, .23f, .79f),
                DeckRing(-1.95f, .922f, 1.02f, 2.47f, .19f, .493f)],
                (r, i) => r switch { 0 => Pine, 1 => i is 2 or 4 ? Bark : Moss, _ => i % 3 == 0 ? Lichen : Moss },
                false);
            // Fixed, capped exercise marker. This whole silhouette is part of the static mesh.
            p.Rod(Pine, new(1.18f, 1.995f, 0), new(5.061f, 2.114f, 0), .104f, 12);
            p.Rod(Moss, new(1.26f, 1.997f, 0), new(2.43f, 2.033f, 0), .155f, 12);
            p.Rod(team, new(4.65f, 2.101f, 0), new(5.075f, 2.115f, 0), .122f, 12);
            p.Rod(Enamel, new(4.901f, 2.109f, 0), new(4.968f, 2.112f, 0), .126f, 12);
            p.Box(team, new(-1.303f, 2.48f, 0), new(.419f, .028f, 1.92f));
            Lid(p, new(-.321f, 2.457f, -.55f), .371f);
            Lid(p, new(.105f, 2.454f, .457f), .317f);
            p.Box(Pine, new(-.831f, 2.569f, .34f), new(.263f, .229f, .427f));
            g.Box(Glass, new(-.692f, 2.612f, .34f), new(.019f, .102f, .349f));
            p.Box(Olive, new(-3.348f, 1.157f, 0), new(.207f, .371f, 1.99f));
            p.Box(Pine, new(3.316f, 1.157f, 0), new(.199f, .121f, 1.4f));
            foreach (int side in Sides)
            {
                p.Box(Pine, new(0, 1.175f, side * 1.378f), new(6.32f, .128f, .691f));
                p.Box(Iron, new(0, 1.261f, side * 1.676f), new(6.3f, .06f, .107f));
                for (int i = 0; i < 7; i++)
                {
                    float x = (i - 3) * .891f;
                    float low = i is 0 or 6 ? .962f : .738f;
                    Color tint = i switch { 1 or 5 => Pine, 3 => Bark, 6 => Lichen, _ => Moss };
                    p.Panel(tint, side * 1.692f, .084f, [new(x - .435f, 1.256f), new(x + .435f, 1.256f),
                        new(x + .404f, low + .037f), new(x - .34f, low)]);
                    p.Box(Iron, new(x - .284f, 1.183f, side * 1.738f), new(.097f, .041f, .019f));
                    p.Box(Ash, new(x + .303f, 1.188f, side * 1.738f), new(.063f, .043f, .019f));
                }
                p.Box(team, new(.891f, 1.007f, side * 1.74f), new(.419f, .458f, .019f));
                p.Box(Enamel, new(.631f, 1.007f, side * 1.74f), new(.053f, .458f, .019f));
                p.Box(Olive, new(-.472f, 1.996f, side * 1.429f), new(2.754f, .448f, .066f));
                for (int i = 0; i < 6; i++)
                {
                    float x = -1.599f + i * .449f;
                    p.Box(i == 3 ? team : i is 0 or 1 ? Moss : Pine, new(x, 2.007f, side * 1.487f),
                        new(.426f, .407f, .109f));
                    p.Box(Iron, new(x, 2.178f, side * 1.548f), new(.359f, .025f, .021f));
                }
                Luggage(p, new(-2.524f, 1.428f, side * 1.444f), 1.11f, side > 0);
                Luggage(p, new(-1.527f, 2.339f, side * 1.252f), .891f, side < 0);
                p.Rod(Webbing, new(-1.837f, 2.431f, side * .78f), new(-2.062f, 3.131f, side * .83f), .01f, 6);
                p.Box(Moss, new(3.002f, 1.26f, side * 1.379f), new(.561f, .252f, .499f));
                Lights(p, g, new(3.283f, 1.259f, side * 1.37f), false);
                Lights(p, g, new(-3.316f, 1.19f, side * 1.293f), true);
            }
        }

        private static void Carrier(Parts p, Parts g, Color team)
        {
            p.Loft([DeckRing(-2.927f, 2.467f, .784f, .432f, .17f, .24f),
                DeckRing(-3.15f, 3.161f, .943f, 1.117f, .169f, .22f),
                DeckRing(-3.202f, 3.215f, 1.431f, 1.331f, .189f, .289f),
                DeckRing(-3.098f, 1.985f, 1.416f, 1.751f, .151f, .279f),
                DeckRing(-2.998f, 1.171f, 1.161f, 2.335f, .124f, .311f)],
                (r, i) => r switch { 0 => Graphite, 1 => Pine, 2 => i == 3 ? Lichen : Moss,
                    _ => i is 1 or 5 ? Moss : Olive }, false);
            Livery(p, team, new(3.215f, 1.331f), new(1.985f, 1.751f));
            p.Box(Moss, new(-.944f, 2.353f, 0), new(3.91f, .081f, 2.289f));
            p.Box(team, new(-1.64f, 2.404f, 0), new(.483f, .039f, 2.238f));
            p.Box(Graphite, new(-3.083f, 1.539f, 0), new(.248f, 1.361f, 1.808f));
            p.Box(Olive, new(-3.219f, 1.539f, 0), new(.043f, 1.259f, 1.681f));
            p.Box(Pine, new(-3.179f, .849f, 0), new(.216f, .146f, 1.95f));
            p.Box(team, new(-3.244f, 1.519f, 0), new(.023f, .22f, 1.639f));
            Lid(p, new(.324f, 2.382f, .513f), .446f);
            Lid(p, new(-.591f, 2.382f, -.479f), .408f);
            p.Box(Pine, new(-2.158f, 2.484f, 0), new(.451f, .231f, 1.16f));
            for (int i = 0; i < 5; i++)
                p.Box(Graphite, new(-2.319f + i * .081f, 2.601f, 0), new(.029f, .029f, 1.012f));
            p.Box(Pine, new(3.183f, 1.263f, 0), new(.18f, .265f, 2.361f));
            p.Box(Iron, new(3.268f, 1.273f, 0), new(.059f, .166f, 1.228f));
            p.Box(Coal, new(3.299f, 1.265f, 0), new(.021f, .127f, .511f));
            foreach (int side in Sides)
            {
                float s = side;
                // The two sloping windscreens follow the slope of the front deck.
                g.Quad(Glass, new(1.89f, 1.831f, s * .062f), new(1.89f, 1.831f, s * 1.061f),
                    new(1.298f, 2.255f, s * .821f), new(1.298f, 2.255f, s * .062f), Vector3.Right);
                p.Rod(Coal, new(1.921f, 1.831f, s * .066f), new(1.327f, 2.255f, s * .066f), .032f);
                p.Rod(Coal, new(1.921f, 1.831f, s * 1.061f), new(1.327f, 2.255f, s * .821f), .032f);
                p.Rod(Pine, new(1.339f, 2.283f, s * .037f), new(1.339f, 2.283f, s * .954f), .053f);
                p.Rod(Coal, new(1.935f, 1.821f, s * 1.005f), new(1.633f, 2.031f, s * .393f), .017f, 6);
                Luggage(p, new(-2.234f, 2.571f, s * .873f), 1.108f, side > 0);
                p.Rod(Webbing, new(-1.223f, 2.322f, s * .891f), new(-1.472f, 3.053f, s * .89f), .009f, 6);
                p.Box(Pine, new(-.149f, 1.319f, s * 1.414f), new(5.705f, .156f, .104f));
                for (int i = 0; i < 4; i++)
                {
                    float x = -2.25f + i * 1.5f;
                    p.Rod(Iron, new(x, .56f, 0), new(x, .566f, s * 1.092f), .098f, 8);
                    p.Box(Pine, new(x, 1.277f, s * 1.225f), new(1.388f, .124f, .47f));
                    foreach (int end in Sides)
                        p.Panel(Pine, s * 1.225f, .47f, [new(x + end * .722f, .987f),
                            new(x + end * .428f, 1.215f), new(x + end * .694f, 1.215f)]);
                    p.Box(Rubber, new(x - .69f, .745f, s * 1.174f), new(.044f, .69f, .466f));
                    p.Box(Bark, new(x - .665f, 1.387f, s * 1.462f), new(.128f, .149f, .045f));
                }
                for (int i = 0; i < 4; i++)
                {
                    float x = -2.328f + i * .986f;
                    p.Panel(Pine, s * 1.41f, .061f, [new(x - .45f, 1.401f), new(x + .456f, 1.401f),
                        new(x + .334f, 1.75f), new(x - .433f, 1.75f)]);
                    p.Box(i == 1 ? team : i == 2 ? Bark : Moss, new(x, 1.576f, s * 1.449f),
                        new(.748f, .276f, .039f));
                    p.Box(Iron, new(x, 1.708f, s * 1.476f), new(.444f, .047f, .034f));
                    float h = i == 3 ? .32f : .156f;
                    float z = 1.424f - (1.993f - h * .5f - 1.751f) * .437f;
                    g.Quad(Glass, new(x - .341f, 1.993f - h * .5f, s * z), new(x + .327f, 1.993f - h * .5f, s * z),
                        new(x + .277f, 1.993f + h * .5f, s * (z - h * .437f)),
                        new(x - .341f, 1.993f + h * .5f, s * (z - h * .437f)), Vector3.Back * s);
                }
                p.Box(Moss, new(3.019f, 1.358f, s * 1.194f), new(.4f, .264f, .495f));
                Lights(p, g, new(3.233f, 1.38f, s * 1.188f), false);
                Lights(p, g, new(-3.183f, 1.437f, s * 1.146f), true);
                p.Box(Rust, new(3.19f, 1.092f, s * .753f), new(.129f, .096f, .137f));
            }
        }

        private static void Distant(Parts p, bool tracked, Color team)
        {
            if (tracked)
            {
                p.Box(Pine, new(0, 1.022f, 0), new(6.591f, .743f, 3.23f));
                p.Box(Moss, new(-.286f, 1.871f, 0), new(3.693f, 1.129f, 2.536f));
                p.Box(team, new(-1.303f, 2.444f, 0), new(.485f, .028f, 2.37f));
                p.Box(Pine, new(3.19f, 2.026f, 0), new(3.752f, .243f, .243f));
                foreach (int s in Sides)
                {
                    p.Panel(Graphite, TankHalfTrack * s, .63f, [new(-3.07f, .68f), new(-2.109f, 0),
                        new(2.109f, 0), new(3.07f, .68f), new(2.702f, .986f), new(-2.702f, .986f)]);
                    p.Box(team, new(.89f, 1.029f, s * 1.62f), new(.478f, .491f, .041f));
                }
                return;
            }
            p.Panel(Moss, 0, 2.7f, [new(-3.14f, .912f), new(2.699f, .912f), new(3.199f, 1.302f),
                new(1.116f, 2.357f), new(-2.94f, 2.357f)]);
            p.Box(team, new(-1.64f, 2.378f, 0), new(.48f, .065f, 2.6f));
            foreach (int s in Sides)
            {
                p.Box(Glass, new(-.64f, 1.973f, s * 1.351f), new(3.353f, .225f, .023f));
                for (int i = 0; i < 4; i++)
                    p.Box(Rubber, new(i * 1.5f - 2.25f, .52f, s * CarrierHalfTrack), new(.927f, .997f, .446f));
            }
        }
    }
}
