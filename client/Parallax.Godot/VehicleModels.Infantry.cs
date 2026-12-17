using System.Runtime.CompilerServices;
using Godot;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    // The actor owns no clock or game state. Only the public relief sampler is needed for foot placement.
    private static readonly ConditionalWeakTable<Node3D, Walker> Walkers = new();
    private static readonly ConditionalWeakTable<Texture2D, Dictionary<Color, Uniform>> Uniforms = new();
    private delegate float BedHeight(float x, float z, out Vector2 gradient);

    internal static Node3D Infantry(Color team, Archipelago terrain, ShaderMaterial paint, ShaderMaterial glass)
    {
        var cache = Uniforms.GetOrCreateValue(terrain.Grain);
        if (!cache.TryGetValue(team, out var kit))
            cache[team] = kit = new Uniform(team, terrain.Grain);
        var root = new Node3D { Name = "Infantry" };
        var rig = new Walker(root, kit, paint, glass, terrain.Height);
        Walkers.Add(root, rig);
        return root;
    }

    internal static void March(Node3D model, float distance, float speed, double seconds, float slope)
    {
        if (Walkers.TryGetValue(model, out var rig))
            rig.Pose(model.Transform, distance, Mathf.Clamp(speed, 0, 1), (float)seconds, Mathf.Clamp(slope, -.65f, .65f));
    }

    // Rigid panels overlap at the elbows, hips and knees. All coordinates are in metres, facing +X.
    private sealed class Walker
    {
        private const float Femur = .439f, Shin = .425f;
        private readonly BedHeight height;
        private readonly Node3D torso, head, pelvis;
        private readonly Limbs left, right;
        private sealed record Limbs(Node3D Thigh, Node3D Calf, Node3D Boot, Node3D Sleeve, Node3D Glove);

        public Walker(Node3D root, Uniform kit, ShaderMaterial paint, ShaderMaterial glass, BedHeight bed)
        {
            height = bed;
            // One range check switches the entire figure together, even while the match is stopped.
            root.AddChild(new MeshInstance3D
            {
                Name = "DistantHull", Mesh = kit.Far, MaterialOverride = paint, VisibilityRangeBegin = 85,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            Node3D Segment(string name, Mesh mesh)
            {
                var node = new MeshInstance3D
                {
                    Name = name, Mesh = mesh, MaterialOverride = kit.Cloth, VisibilityParent = "../DistantHull"
                };
                root.AddChild(node);
                return node;
            }
            pelvis = Segment("Belt", kit.Belt);
            torso = Segment("Body", kit.Jacket);
            head = Segment("Head", kit.Head);
            head.AddChild(new MeshInstance3D { Name = "Visor", Mesh = kit.Visor, MaterialOverride = glass });
            Limbs Pair(string side, Uniform.LimbParts parts) => new(
                Segment(side + "Thigh", parts.Thigh), Segment(side + "Calf", parts.Calf),
                Segment(side + "Boot", kit.Boot), Segment(side + "Sleeve", parts.Sleeve),
                Segment(side + "Glove", parts.Glove));
            left = Pair("Left", kit.Left);
            right = Pair("Right", kit.Right);
            Pose(root.Transform, 0, 0, 0, 0);
        }

        // During stance the heel travels back exactly as far as the root advances. The swing phase
        // recovers a full stride with matching end velocities, toe-off, knee lift and heel strike.
        private Transform3D Foot(Transform3D root, float phase, float side, float drive, float stance)
        {
            float swing = Mathf.Clamp((phase - stance) / (1 - stance), 0, 1);
            float arc = Mathf.Sin(Mathf.Pi * swing);
            float lift = arc * arc * drive;
            float toe = .095f * drive * Mathf.Cos((phase + .04f) * Mathf.Tau)
                - lift * (.72f + .80f * Mathf.Cos(swing * Mathf.Pi));
            float travel = stance - .063f - 2 * phase + 2 * Mathf.SmoothStep(0, 1, swing);
            var flat = new Vector3(Mathf.Lerp(.058f * side, travel, drive), 0,
                side * (.143f - .048f * drive + .033f * lift));
            var point = root * flat;
            height(point.X, point.Z, out var gradient);
            // Rotate the sole into the relief triangle's plane before lifting the toe. A second
            // contact test at each end keeps the boot above neighbouring triangles on a crest.
            gradient = gradient.LimitLength(.83f);
            var up = root.Basis.Transposed() * new Vector3(-gradient.X, 1, -gradient.Y).Normalized();
            var facing = Vector3.Right.Rotated(Vector3.Up, -side * (.105f - .065f * drive));
            var lateral = facing.Cross(up).Normalized();
            var ankle = new Basis(up.Cross(lateral), up, lateral) * new Basis(Vector3.Back, toe);
            float Contact(float offset)
            {
                var sole = ankle.X * offset - ankle.Y * .104f;
                var p = point + root.Basis * sole;
                return height(p.X, p.Z, out _) - root.Origin.Y - sole.Y;
            }
            flat.Y = Mathf.Max(Mathf.Max(Contact(-.072f), Contact(.185f)), Contact(0)) + lift * .175f;
            return new(ankle, flat);
        }

        private static float Reach(Vector3 joint, Vector3 ankle)
        {
            float dx = joint.X - ankle.X, dz = joint.Z - ankle.Z;
            const float span = Femur + Shin - .004f;
            return ankle.Y + Mathf.Sqrt(Mathf.Max(.12f, span * span - dx * dx - dz * dz)) - joint.Y;
        }

        private static void Leg(Limbs limb, Vector3 hip, Transform3D foot)
        {
            // Solve two fixed lengths with the knee pointing forward. Never integrate by frame count.
            var delta = foot.Origin - hip;
            var axis = delta.Normalized();
            float span = Mathf.Clamp(delta.Length(), .12f, Femur + Shin);
            float along = .5f * (span + (Femur * Femur - Shin * Shin) / span);
            var bend = (Vector3.Right - axis * axis.X).Normalized();
            var knee = hip + axis * along + bend * Mathf.Sqrt(Mathf.Max(0, Femur * Femur - along * along));
            static Basis Frame(Vector3 up)
            {
                var y = up.Normalized();
                var x = y.Cross(Vector3.Back).Normalized();
                return new(x, y, x.Cross(y));
            }
            limb.Thigh.Transform = new(Frame(hip - knee), hip);
            limb.Calf.Transform = new(Frame(knee - foot.Origin), knee);
            limb.Boot.Transform = foot;
        }

        private void Arm(Limbs limb, float side, float lead, float drive, float breath)
        {
            float swing = -.30f - drive * .33f - .54f * lead * side;
            float elbow = .54f + drive * .85f + side * lead * .11f + breath * .023f;
            var shoulder = torso.Transform * new Transform3D(new Basis(Vector3.Right, -side * .139f)
                * new Basis(Vector3.Back, swing), new(.006f, .516f, .208f * side));
            limb.Sleeve.Transform = shoulder;
            limb.Glove.Transform = shoulder * new Transform3D(new Basis(Vector3.Up, side * .15f)
                * new Basis(Vector3.Back, elbow), new(0, -.308f, 0));
        }

        public void Pose(Transform3D root, float distance, float drive, float seconds, float slope)
        {
            float cycle = Mathf.PosMod(distance * .5f, 1);
            float stance = .38f - .13f * Mathf.SmoothStep(.06f, .50f, Mathf.Abs(slope));
            float phase = (cycle - .5f * stance) * Mathf.Tau;
            float lead = -Mathf.Sin(phase) * drive, shift = Mathf.Cos(phase) * drive;
            float breath = Mathf.Sin(1.93f * seconds);
            var a = Foot(root, Mathf.PosMod(cycle + .5f, 1), -1, drive, stance);
            var b = Foot(root, cycle, +1, drive, stance);
            var hips = new Basis(Vector3.Up, .158f * lead) * new Basis(Vector3.Right, .058f * shift);
            var joint = hips.Z * .097f;
            var center = new Vector3(-.018f - .024f * drive, 0, .026f * shift);
            float bounce = .5f - .5f * Mathf.Cos(2 * phase);
            float desired = Mathf.Lerp(.946f, .846f + .104f * bounce, drive);
            center.Y = Mathf.Min(desired, Mathf.Min(Reach(center - joint, a.Origin), Reach(center + joint, b.Origin)));
            pelvis.Transform = new(hips, center);
            Leg(left, center - joint, a);
            Leg(right, center + joint, b);

            float lean = -.066f - .135f * drive - .23f * slope * drive + .008f * breath;
            var spine = new Basis(Vector3.Up, -.177f * lead) * new Basis(Vector3.Back, lean)
                * new Basis(Vector3.Right, -.047f * shift);
            torso.Transform = new(spine, center + Vector3.Up * (.005f * breath));
            var neck = torso.Transform * new Vector3(.027f, .60f, 0);
            var gaze = new Basis(Vector3.Up, -.049f * lead + .119f * Mathf.Sin(.79f * seconds))
                * new Basis(Vector3.Back, -.044f + .022f * breath + .26f * slope);
            head.Transform = new(gaze, neck);
            Arm(left, -1, lead, drive, breath);
            Arm(right, +1, lead, drive, breath);
        }
    }

    private sealed class Uniform
    {
        internal sealed record LimbParts(Mesh Thigh, Mesh Calf, Mesh Sleeve, Mesh Glove);
        public readonly Mesh Belt, Jacket, Head, Visor, Boot, Far;
        public readonly LimbParts Left, Right;
        public readonly ShaderMaterial Cloth;
        private static readonly Color Fabric = new("77765480"), Canvas = new("726c4c"),
            Trim = new("544f38"), Hem = new("938864"), Seam = new("39392c"),
            Leather = new("443a2f"), Felt = new("312f27"), Laces = new("a39779"),
            Skin = new("b88769"), Charcoal = new("1e2120");

        // Half alpha marks cloth cut from the patterned roll. Pattern and threads stay in garment
        // space as the limbs rotate. At a distance the weave and patches blend into the base tint.
        private const string Textile = """
            shader_type spatial;
            render_mode diffuse_burley, specular_schlick_ggx;
            uniform sampler2D grain : filter_linear_mipmap, repeat_enable;
            varying vec3 cut;
            void vertex() { cut = VERTEX; }
            void fragment() {
                vec2 uv = vec2(cut.x + cut.z * .82, cut.y + cut.z * .34);
                float fine = texture(grain, uv * 6.7).r;
                float fleck = texture(grain, uv * 2.1).r;
                float near_fabric = 1. - smoothstep(1.5, 9., length(VERTEX));
                vec3 albedo = COLOR.rgb;
                if (COLOR.a < .8) {
                    float soft = .01 + .11 * (1. - near_fabric);
                    float noise = texture(grain, uv * .63).r + .28 * (fleck - .5);
                    vec3 print_color = mix(vec3(.232,.248,.163), vec3(.427,.455,.301),
                        smoothstep(.415 - soft, .415 + soft, noise));
                    print_color = mix(print_color, vec3(.59,.535,.38),
                        smoothstep(.552 - soft, .552 + soft, noise));
                    print_color = mix(print_color, vec3(.285,.231,.165),
                        smoothstep(.675 - soft, .675 + soft, noise));
                    albedo = mix(albedo, print_color, .92);
                }
                float thread = sin(uv.x * 1780.) * sin(uv.y * 1940.) * (1. - smoothstep(.32, 1.1, length(VERTEX)));
                float lightness = dot(albedo, vec3(.23, .68, .09));
                albedo = mix(vec3(lightness), albedo, .81);
                ALBEDO = albedo * (.81 + .10 * (fleck - .5) + .25 * (fine - .5) + .046 * thread);
                ROUGHNESS = .86;
                SPECULAR = .17;
            }
            """;

        public Uniform(Color team, Texture2D grain)
        {
            Cloth = new ShaderMaterial { Shader = new Shader { Code = Textile } };
            Cloth.SetShaderParameter("grain", grain);
            Belt = Waist();
            Jacket = Body(team);
            (Head, Visor) = Helmet(team);
            Boot = BootMesh();
            Left = Side(-1, team);
            Right = Side(1, team);
            Far = Outline(team);
        }

        // Each section describes height, fore/aft centre, depth radius and lateral radius.
        private static void Tube(Parts p, Color color, float z, params (float Y, float X, float Depth, float Width)[] shape)
        {
            const int points = 16;
            var rings = new Vector3[shape.Length][];
            for (int r = 0; r < shape.Length; r++)
            {
                var s = shape[r];
                rings[r] = new Vector3[points];
                for (int i = 0; i < points; i++)
                {
                    float theta = Mathf.Tau * i / points;
                    rings[r][i] = new Vector3(s.X + s.Depth * Mathf.Cos(theta), s.Y, z + s.Width * Mathf.Sin(theta));
                }
            }
            p.Loft(rings, (_, _) => color);
        }

        private static void Pouch(Parts p, Vector3 center, Vector3 size)
        {
            var face = center + Vector3.Right * (.5f * size.X * Mathf.Sign(center.X));
            p.Box(Trim, center, size);
            p.Box(Canvas, face, new(.012f, .91f * size.Y, .945f * size.Z));
            p.Box(Hem, face + Vector3.Up * (.314f * size.Y), new(.023f, .33f * size.Y, .975f * size.Z));
            p.Box(Trim, face, new(.026f, .58f * size.Y, .021f));
            p.Box(Seam, face + Vector3.Down * (.20f * size.Y), new(.029f, .021f, .025f));
        }

        private static Mesh Waist()
        {
            var p = new Parts();
            Tube(p, Fabric, 0, (-.078f, -.017f, .081f, .132f), (-.038f, -.011f, .141f, .187f),
                (.043f, -.016f, .136f, .179f), (.113f, 0, .108f, .15f));
            Tube(p, Seam, 0, (.058f, -.006f, .142f, .183f), (.112f, -.002f, .133f, .17f));
            p.Box(Graphite, new(.135f, .084f, 0), new(.025f, .047f, .07f));
            p.Box(Trim, new(.148f, .084f, 0), new(.009f, .028f, .042f));
            foreach (int s in Sides)
            {
                Pouch(p, new(-.105f, .051f, .132f * s), new(.11f, .118f, .11f));
                p.Box(Trim, new(.083f, .083f, .136f * s), new(.033f, .06f, .041f));
            }
            return p.Mesh();
        }

        private static Mesh Body(Color team)
        {
            var p = new Parts();
            Tube(p, Fabric, 0, (.044f, 0, .115f, .147f), (.112f, -.004f, .138f, .171f),
                (.151f, .008f, .133f, .169f), (.206f, .001f, .111f, .154f),
                (.375f, 0, .137f, .194f), (.478f, .004f, .146f, .201f),
                (.534f, .009f, .124f, .209f), (.565f, .002f, .091f, .168f), (.604f, .022f, .078f, .084f));
            Tube(p, Trim, 0, (.171f, .005f, .136f, .18f), (.237f, .01f, .14f, .18f),
                (.393f, .008f, .158f, .198f), (.496f, .008f, .145f, .176f), (.548f, .014f, .12f, .126f));
            Tube(p, Seam, 0, (.539f, .014f, .104f, .109f), (.591f, .022f, .094f, .095f),
                (.647f, .028f, .079f, .082f));
            Tube(p, Canvas, 0, (.555f, .015f, .102f, .105f), (.577f, .022f, .112f, .115f),
                (.593f, .026f, .105f, .106f));

            // Front webbing, padded shoulder straps, small stitched identity tabs.
            p.Box(Canvas, new(.144f, .382f, 0), new(.037f, .221f, .221f));
            for (int i = 0; i < 5; i++)
                p.Box(i % 2 == 0 ? Hem : Trim, new(.167f, .348f + i * .027f, 0), new(.009f, .018f, .215f));
            foreach (int s in Sides)
            {
                float z = .129f * s;
                p.Rod(Seam, new(-.17f, .518f, z), new(-.025f, .555f, z), .033f);
                p.Rod(Canvas, new(-.057f, .558f, z), new(.065f, .545f, z), .031f);
                p.Rod(Canvas, new(.063f, .545f, z), new(.136f, .444f, z), .031f);
                p.Box(Seam, new(.138f, .462f, z), new(.028f, .057f, .064f), new Basis(Vector3.Back, .373f));
                p.Box(Hem, new(.154f, .462f, z), new(.01f, .032f, .037f), new Basis(Vector3.Back, .373f));
                p.Rod(Trim, new(.136f, .427f, z), new(.128f, .316f, z), .023f);
                for (int i = 0; i < 4; i++)
                    p.Box(Seam, new(.170f, .403f, s * (.031f + i * .024f)), new(.008f, .107f, .004f));
            }
            p.Box(Seam, new(.178f, .446f, 0), new(.012f, .056f, .129f));
            p.Box(team, new(.186f, .446f, 0), new(.006f, .039f, .111f));
            for (int i = -1; i <= 1; i++)
                Pouch(p, new(.155f, .253f, i * .099f), new(.085f, .164f, .094f));

            // A shaped daypack with a folded storm flap, cinch straps and a rolled bedroll.
            Tube(p, Seam, 0, (.14f, -.187f, .056f, .106f), (.183f, -.185f, .094f, .168f),
                (.47f, -.191f, .091f, .158f), (.53f, -.174f, .083f, .111f));
            Tube(p, Canvas, 0, (.155f, -.216f, .066f, .092f), (.184f, -.207f, .096f, .15f),
                (.211f, -.21f, .104f, .161f), (.362f, -.213f, .095f, .156f),
                (.471f, -.211f, .098f, .152f), (.543f, -.185f, .076f, .112f));
            Tube(p, Fabric, 0, (.42f, -.217f, .105f, .169f), (.45f, -.211f, .107f, .176f),
                (.523f, -.198f, .1f, .163f), (.556f, -.184f, .066f, .12f));
            p.Rod(Trim, new(-.218f, .153f, -.197f), new(-.218f, .153f, .197f), .064f, 16);
            foreach (int s in Sides)
            {
                Pouch(p, new(-.204f, .299f, s * .15f), new(.094f, .172f, .085f));
                float z = s * .095f;
                p.Box(Seam, new(-.29f, .353f, z), new(.015f, .275f, .028f));
                p.Box(Trim, new(-.305f, .385f, z), new(.014f, .046f, .039f));
                p.Rod(Seam, new(-.218f, .153f, z), new(-.218f, .153f, z + .029f * s), .068f, 16);
            }
            Pouch(p, new(-.301f, .303f, 0), new(.063f, .158f, .143f));
            p.Box(team, new(-.343f, .341f, 0), new(.007f, .031f, .096f));
            return p.Mesh();
        }

        private static (Mesh Head, Mesh Visor) Helmet(Color team)
        {
            var p = new Parts();
            var glass = new Parts();
            Tube(p, Skin, 0, (.01f, .032f, .059f, .057f), (.049f, .017f, .091f, .074f),
                (.095f, .012f, .103f, .084f), (.142f, .002f, .108f, .088f),
                (.207f, -.005f, .086f, .068f));
            // The raised neck gaiter passes over the nose and tucks behind the chin straps.
            Tube(p, Felt, 0, (-.035f, .002f, .079f, .082f), (.005f, .009f, .089f, .087f),
                (.036f, .018f, .093f, .089f), (.066f, .027f, .102f, .078f),
                (.083f, .023f, .111f, .078f), (.096f, .027f, .109f, .079f), (.113f, .04f, .094f, .074f));
            Tube(p, Trim, 0, (-.002f, .019f, .087f, .085f), (.021f, .01f, .102f, .093f),
                (.038f, .022f, .098f, .086f), (.046f, .022f, .092f, .083f));
            p.Rod(Trim, new(.112f, .04f, 0), new(.135f, .101f, 0), .002f, 6);
            foreach (int side in Sides)
            {
                float s = side;
                // Smoked eye protection follows the curve of the cheek towards the temple.
                var lens = new Basis(Vector3.Up, -.38f * s);
                var center = new Vector3(.109f, .13f, s * .048f);
                p.Box(Charcoal, center, new(.031f, .071f, .094f), lens);
                glass.Box(new("426478"), center + lens.X * .016f, new(.008f, .052f, .082f), lens);
                p.Rod(Seam, new(.084f, .129f, .084f * s), new(-.086f, .131f, .08f * s), .012f);
                p.Rod(Trim, new(.029f, .137f, .088f * s), new(.068f, .042f, .079f * s), .009f);
                p.Rod(Trim, new(-.055f, .12f, .085f * s), new(.05f, .021f, .064f * s), .007f);
                p.Rod(Charcoal, new(-.013f, .102f, .079f * s), new(-.013f, .102f, .105f * s), .043f, 16);
                p.Rod(Trim, new(-.013f, .103f, .105f * s), new(-.013f, .103f, .117f * s), .034f, 16);
                p.Rod(Canvas, new(-.013f, .103f, .118f * s), new(-.021f, .17f, .113f * s), .008f);
            }
            Tube(p, Charcoal, 0, (.14f, -.008f, .141f, .115f), (.161f, -.003f, .148f, .123f));
            Tube(p, Fabric, 0, (.153f, -.002f, .15f, .123f), (.175f, -.004f, .148f, .123f),
                (.208f, -.009f, .134f, .114f), (.241f, -.013f, .109f, .094f),
                (.264f, -.013f, .076f, .069f), (.276f, -.013f, .034f, .034f), (.278f, -.013f, .007f, .007f));
            Tube(p, Trim, 0, (.165f, -.003f, .151f, .125f), (.186f, -.003f, .146f, .124f));
            Tube(p, team, 0, (.174f, -.003f, .15f, .126f), (.182f, -.003f, .148f, .126f));
            foreach (int s in Sides)
            {
                var edge = new Vector3(-.02f, .274f, .027f * s);
                p.Rod(Hem, edge, new(.072f, .253f, .033f * s), .004f, 6);
                p.Rod(Hem, edge, new(-.106f, .252f, .033f * s), .004f, 6);
                p.Box(Trim, new(-.002f, .176f, .123f * s), new(.095f, .015f, .01f));
            }
            return (p.Mesh(), glass.Mesh());
        }

        private static LimbParts Side(int side, Color team)
        {
            var thigh = new Parts();
            Tube(thigh, Fabric, 0, (-.487f, .002f, .045f, .05f), (-.45f, .002f, .082f, .075f),
                (-.39f, 0, .081f, .08f), (-.361f, -.004f, .09f, .084f),
                (-.322f, .002f, .084f, .079f), (-.227f, -.003f, .097f, .082f),
                (-.11f, -.006f, .102f, .091f), (-.029f, -.009f, .108f, .097f), (.053f, -.006f, .081f, .082f));
            thigh.Box(Trim, new(0, -.217f, .091f * side), new(.155f, .173f, .043f));
            thigh.Box(Canvas, new(0, -.215f, .117f * side), new(.141f, .16f, .014f));
            thigh.Box(Hem, new(0, -.164f, .125f * side), new(.15f, .055f, .016f));
            thigh.Box(Trim, new(0, -.177f, .137f * side), new(.022f, .035f, .011f));
            Tube(thigh, Trim, 0, (-.405f, -.001f, .085f, .081f), (-.382f, -.001f, .086f, .083f));

            var calf = new Parts();
            Tube(calf, Fabric, 0, (-.382f, .005f, .057f, .055f), (-.339f, .005f, .076f, .063f),
                (-.306f, .004f, .084f, .076f), (-.284f, .007f, .072f, .069f),
                (-.256f, -.006f, .081f, .071f), (-.157f, -.009f, .084f, .075f),
                (-.086f, -.001f, .076f, .071f), (.012f, 0, .082f, .077f), (.062f, 0, .052f, .057f));
            Tube(calf, Seam, 0, (-.092f, -.003f, .085f, .075f), (-.063f, -.001f, .081f, .074f));
            Tube(calf, Trim, 0, (-.094f, .059f, .029f, .045f), (-.044f, .06f, .045f, .075f),
                (.024f, .063f, .046f, .076f), (.065f, .055f, .028f, .051f));
            calf.Box(Hem, new(.106f, -.006f, 0), new(.008f, .065f, .066f));
            for (int i = -1; i < 2; i++)
                calf.Box(Trim, new(.111f, -.006f + .017f * i, 0), new(.004f, .006f, .052f));

            var arm = new Parts();
            Tube(arm, Fabric, 0, (-.363f, 0, .032f, .04f), (-.316f, -.002f, .064f, .061f),
                (-.286f, .004f, .068f, .067f), (-.26f, -.008f, .071f, .062f),
                (-.212f, .002f, .067f, .063f), (-.136f, 0, .075f, .072f),
                (-.051f, 0, .088f, .076f), (.009f, 0, .085f, .073f), (.052f, 0, .064f, .054f),
                (.069f, 0, .03f, .024f));
            arm.Box(Trim, new(0, -.119f, .071f * side), new(.108f, .127f, .026f));
            arm.Box(Hem, new(0, -.081f, .087f * side), new(.107f, .045f, .01f));
            arm.Box(Seam, new(0, -.14f, .087f * side), new(.093f, .058f, .011f));
            arm.Box(team, new(0, -.14f, .094f * side), new(.078f, .046f, .006f));
            Tube(arm, team, 0, (-.235f, .001f, .071f, .068f), (-.202f, .001f, .072f, .068f));

            var hand = new Parts();
            Tube(hand, Fabric, 0, (-.257f, 0, .043f, .042f), (-.205f, .002f, .061f, .056f),
                (-.171f, .003f, .057f, .052f), (-.142f, .002f, .067f, .063f),
                (-.103f, .004f, .067f, .061f), (-.072f, -.004f, .064f, .057f),
                (-.044f, .005f, .07f, .061f), (.022f, .002f, .059f, .056f), (.047f, 0, .032f, .036f));
            Tube(hand, Trim, 0, (-.258f, 0, .052f, .045f), (-.204f, 0, .059f, .055f));
            Tube(hand, Leather, 0, (-.397f, .011f, .026f, .021f), (-.367f, .003f, .047f, .035f),
                (-.316f, .002f, .056f, .034f), (-.276f, .001f, .039f, .028f),
                (-.241f, 0, .045f, .041f));
            for (int i = 0; i < 4; i++)
            {
                float x = .038f - i * .024f;
                float y = -.39f + i * .007f;
                hand.Rod(Felt, new(x, -.333f, side * .022f), new(x, y, side * .012f), .012f, 8);
                hand.Rod(Leather, new(x, y, side * .012f), new(x, y + .013f, -side * .028f), .012f, 8);
            }
            hand.Rod(Trim, new(.045f, -.303f, 0), new(.04f, -.35f, -.035f * side), .018f);
            hand.Rod(Leather, new(.04f, -.35f, -.035f * side), new(.01f, -.368f, -.039f * side), .015f);
            if (side < 0)
            {
                Tube(hand, Charcoal, 0, (-.262f, 0, .053f, .049f), (-.231f, 0, .059f, .052f));
                hand.Rod(Graphite, new(0, -.247f, -.05f), new(0, -.247f, -.064f), .025f, 16);
                hand.Rod(Charcoal, new(0, -.247f, -.064f), new(0, -.247f, -.066f), .019f, 16);
            }
            return new(thigh.Mesh(), calf.Mesh(), arm.Mesh(), hand.Mesh());
        }

        private static Mesh BootMesh()
        {
            var p = new Parts();
            Tube(p, Charcoal, 0, (-.104f, .062f, .142f, .057f), (-.093f, .062f, .151f, .066f),
                (-.073f, .062f, .151f, .066f));
            Tube(p, Leather, 0, (-.074f, .062f, .149f, .065f), (-.05f, .062f, .145f, .065f),
                (-.021f, .046f, .115f, .063f), (.012f, .003f, .075f, .063f),
                (.085f, -.003f, .067f, .063f), (.109f, -.004f, .067f, .061f));
            Tube(p, Trim, 0, (.064f, -.004f, .072f, .067f), (.111f, -.006f, .073f, .069f),
                (.131f, -.004f, .064f, .061f));
            for (int i = 0; i < 7; i++)
                p.Box(Felt, new(-.051f + .037f * i, -.097f, 0), new(.021f, .016f, .104f));
            for (int i = 0; i < 5; i++)
            {
                int s = i % 2 == 0 ? 1 : -1;
                float y = -.019f + .016f * i, x = .081f - .004f * i;
                p.Rod(Laces, new(x, y, s * .035f), new(x - .004f, y + .013f, s * -.035f), .003f, 6);
            }
            return p.Mesh();
        }

        private static Mesh Outline(Color team)
        {
            var p = new Parts();
            p.Box(Olive, new(.018f, 1.235f, 0), new(.30f, .647f, .368f));
            p.Box(Trim, new(-.166f, 1.297f, 0), new(.215f, .403f, .314f));
            p.Box(Leather, new(.074f, 1.654f, 0), new(.203f, .22f, .192f));
            p.Box(Olive, new(.061f, 1.733f, 0), new(.263f, .152f, .218f));
            p.Box(team, new(.06f, 1.697f, 0), new(.269f, .045f, .224f));
            foreach (int s in Sides)
            {
                p.Box(Olive, new(0, .493f, .117f * s), new(.171f, .919f, .151f));
                p.Box(Leather, new(.043f, .082f, .117f * s), new(.26f, .164f, .135f));
                p.Box(Olive, new(.052f, 1.218f, .214f * s), new(.138f, .548f, .125f));
                p.Box(team, new(.052f, 1.355f, .214f * s), new(.146f, .086f, .136f));
            }
            return p.Mesh();
        }
    }
}
