using System.Runtime.CompilerServices;
using Godot;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    // The exercise jet faces +X like the other models. Only the two tail panels and
    // the warm reflections in the exhaust recesses change relative to the airframe.
    private sealed record JetMeshes(Mesh Hull, Mesh Glazing, Mesh Canopy, Mesh Left, Mesh Right,
        Mesh Reflection, Mesh Silhouette, StandardMaterial3D Tint, StandardMaterial3D Light);
    private static readonly ConditionalWeakTable<Texture2D, Dictionary<Color, JetMeshes>> JetCache = new();
    private static readonly Vector3 JetPivot = new(-5.02f, -.066f, 0);
    private static readonly Vector3 JetAft = new(-6.292f, -.133f, .708f);

    internal static Node3D Jet(Color team, Archipelago terrain, ShaderMaterial paint, ShaderMaterial glass)
    {
        var cache = JetCache.GetOrCreateValue(terrain.Grain);
        if (!cache.TryGetValue(team, out var kit))
            cache[team] = kit = JetArtist.Build(team);
        var root = new Node3D { Name = "ExerciseJet" };
        var box = kit.Hull.GetAabb().Grow(.4f);
        const float limit = 437f;
        void Add(string name, Mesh mesh, Material material, Vector3 pivot = default,
            bool shadow = true, bool far = false)
        {
            root.AddChild(new MeshInstance3D
            {
                Name = name, Mesh = mesh, MaterialOverride = material, Position = pivot,
                CustomAabb = new(box.Position - pivot, box.Size),
                CastShadow = shadow ? GeometryInstance3D.ShadowCastingSetting.On :
                    GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeBegin = far ? limit : 0, VisibilityRangeEnd = far ? 0 : limit
            });
        }
        Add("LeftTail", kit.Left, paint, JetPivot);
        Add("RightTail", kit.Right, paint, JetPivot);
        Add("LeftGlow", kit.Reflection, kit.Light, new(JetAft.X, JetAft.Y, -JetAft.Z), false);
        Add("RightGlow", kit.Reflection, kit.Light, JetAft, false);
        Add("Body", kit.Hull, paint);
        Add("Glass", kit.Glazing, glass);
        Add("Canopy", kit.Canopy, kit.Tint, shadow: false);
        Add("DistantHull", kit.Silhouette, paint, shadow: false, far: true);
        FlyJet(root, 0, 0, 0, 0);
        return root;
    }

    internal static void FlyJet(Node3D model, float bank, float pitch, float speed, double seconds)
    {
        // Absolute inputs keep a paused or reloaded pose independent of the rendering rate.
        float roll = Mathf.Clamp(bank * .39f, -.21f, .21f);
        float rise = Mathf.Clamp(pitch * .73f, -.16f, .16f);
        model.GetChild<Node3D>(0).Rotation = Vector3.Back * (rise - roll);
        model.GetChild<Node3D>(1).Rotation = Vector3.Back * (rise + roll);
        float strength = Mathf.Sqrt(Mathf.Clamp(speed, 0, 1));
        for (int i = 2; i < 4; i++)
        {
            var reflection = model.GetChild<Node3D>(i);
            reflection.Visible = strength > .06f;
            float size = strength * (.963f + .036f * Mathf.Sin((float)(seconds * 15.1) + 1.7f * i));
            reflection.Scale = new(1, Mathf.Max(.02f, size), Mathf.Max(.02f, size));
        }
    }

    private static class JetArtist
    {
        private static readonly Color Slate = new("626f78"), Grey = new("88959c"), Sky = new("abb9bd"),
            Dark = new("394652"), Joint = new("485862"), Black = new("192129"), Metal = new("686965");

        public static JetMeshes Build(Color team)
        {
            Parts p = new(), windows = new(), canopy = new(), light = new(), far = new();
            Hull(p, team);
            Cockpit(p, windows, canopy);
            foreach (int side in Sides)
            {
                Wing(p, windows, team, side);
                Fairing(p, team, side);
                Fin(p, team, side);
            }
            Glow(light);
            Silhouette(far, team);
            return new(p.Mesh(), windows.Mesh(), canopy.Mesh(), Tail(-1, team), Tail(1, team),
                light.Mesh(), far.Mesh(),
                new StandardMaterial3D
                {
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    AlbedoColor = new(.26f, .41f, .48f, .46f),
                    Metallic = .37f, Roughness = .091f, MetallicSpecular = .76f
                },
                new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true
                });
        }

        private static Vector3[] Section(float x, float y, float w, float h, float z = 0, int samples = 28)
        {
            var ring = new Vector3[samples];
            for (int i = 0; i < samples; ++i)
            {
                float theta = Mathf.Tau * i / samples;
                ring[i] = new(x, y + h * Mathf.Cos(theta), z + w * Mathf.Sin(theta));
            }
            return ring;
        }

        private static void Hull(Parts p, Color team)
        {
            p.Loft([
                Section(-5.89f, .17f, .029f, .05f), Section(-5.68f, .18f, .27f, .136f),
                Section(-5.04f, .14f, .71f, .301f), Section(-4.28f, .1f, 1.14f, .46f),
                Section(-3.81f, .08f, 1.23f, .49f), Section(-3.775f, .08f, 1.24f, .5f),
                Section(-3.32f, .066f, 1.31f, .55f), Section(-1.4f, .024f, 1.49f, .625f),
                Section(-.62f, .035f, 1.45f, .649f), Section(.38f, .04f, 1.29f, .69f),
                Section(1.26f, .044f, .944f, .675f), Section(1.67f, .03f, .772f, .664f),
                Section(2.46f, .016f, .688f, .619f), Section(3.22f, .01f, .657f, .566f),
                Section(3.874f, -.04f, .6f, .49f), Section(4.2f, -.055f, .563f, .459f),
                Section(4.39f, -.06f, .546f, .442f), Section(4.426f, -.061f, .541f, .439f),
                Section(4.61f, -.075f, .514f, .408f), Section(4.657f, -.08f, .505f, .402f),
                Section(5.09f, -.105f, .443f, .352f), Section(5.82f, -.145f, .31f, .238f),
                Section(6.5f, -.184f, .142f, .121f), Section(6.927f, -.192f, .039f, .043f),
                Section(7.02f, -.195f, .012f, .012f)
            ], (r, i) => r switch
            {
                4 or 18 => Joint,
                16 => Ivory,
                15 or 17 => team,
                > 18 => i is >= 9 and <= 18 ? Grey : Slate,
                _ when i is >= 9 and <= 18 => Sky,
                _ when i is 5 or 22 && r is >= 10 and < 15 => team,
                _ when i < 3 || i > 24 => Dark,
                _ => r is 6 or 9 or 10 ? Slate : Grey
            });
            // A broad dorsal spine with a subtle change in finish at every panel break.
            p.Loft([
                Section(-4.55f, .49f, .045f, .027f), Section(-3.67f, .53f, .21f, .089f),
                Section(-2.34f, .57f, .29f, .135f), Section(-2.32f, .57f, .29f, .135f),
                Section(-.98f, .59f, .4f, .22f), Section(.85f, .594f, .48f, .323f),
                Section(1.78f, .595f, .447f, .35f), Section(1.954f, .588f, .411f, .304f)
            ], (r, i) => r == 2 ? Dark : i is 0 or 27 ? Grey : Slate);
        }

        private static void Cockpit(Parts p, Parts windows, Parts canopy)
        {
            // Raised sills run along the actual edge of the smoked bubble.
            (float X, float Y, float W, float H)[] profile =
            [
                (1.45f, .636f, .28f, .265f), (1.87f, .649f, .414f, .404f),
                (2.19f, .663f, .46f, .51f), (2.59f, .656f, .479f, .593f),
                (2.961f, .629f, .471f, .61f), (3.32f, .583f, .436f, .557f),
                (3.48f, .561f, .416f, .495f), (3.846f, .47f, .347f, .33f),
                (4.189f, .392f, .217f, .145f), (4.387f, .336f, .065f, .063f)
            ];
            var shell = profile.Select(r => Section(r.X, r.Y, r.W, r.H)).ToArray();
            canopy.Loft(shell, (_, _) => Glass);
            foreach (int frame in new[] { 1, 6 })
            {
                var ring = shell[frame];
                for (int i = -7; i < 7; i++)
                    p.Rod(Dark, ring[(28 + i) % 28], ring[(29 + i) % 28], .022f, 7);
            }
            foreach (int side in Sides)
            {
                int rim = side > 0 ? 7 : 21;
                for (int j = 1; j < shell.Length; j++)
                    p.Rod(Dark, shell[j - 1][rim], shell[j][rim], .026f, 8);
            }
            p.Loft(profile.Select(r => Section(r.X, r.Y - .063f, r.W, .136f)).ToArray(),
                (_, _) => Black);
            p.Box(Black, new(2.52f, .815f, 0), new(.193f, .447f, .417f), new Basis(Vector3.Back, .163f));
            p.Box(Olive, new(2.72f, .774f, 0), new(.309f, .249f, .401f));
            p.Loft([Section(2.6f, .964f, .033f, .065f), Section(2.687f, .98f, .117f, .137f),
                Section(2.781f, .98f, .126f, .146f), Section(2.873f, .984f, .089f, .101f)],
                (_, _) => Ivory);
            windows.Loft([Section(2.769f, .982f, .128f, .079f), Section(2.87f, .975f, .11f, .082f),
                Section(2.92f, .973f, .056f, .058f)], (_, _) => Glass);
            p.Panel(Dark, 0, .528f, [new(3.19f, .527f), new(3.858f, .475f),
                new(3.523f, .722f), new(3.181f, .814f)]);
        }

        private readonly record struct Plan(float Span, float Lead, float Back, float Y, float Depth)
        {
            public Vector3[] Foil(int side)
            {
                var ring = new Vector3[24];
                for (int i = 0; i < ring.Length; ++i)
                {
                    float a = i * Mathf.Tau / ring.Length;
                    float t = .5f * (1 - Mathf.Cos(a));
                    float height = Depth * (Mathf.Sin(a) * (1 - .77f * t) + .58f * t * (1 - t));
                    ring[i] = new(Mathf.Lerp(Lead, Back, t), Y + height, Span * side);
                }
                return ring;
            }
        }

        private static void Wing(Parts p, Parts windows, Color team, int side)
        {
            Plan[] plan =
            [
                new(.38f, 3.5f, -4.01f, .146f, .29f), new(.84f, 2.1f, -4.16f, .133f, .261f),
                new(1.32f, 1.42f, -4.23f, .108f, .228f), new(1.666f, 1.006f, -4.122f, .084f, .192f),
                new(2.363f, .436f, -3.747f, .056f, .152f), new(2.385f, .418f, -3.737f, .055f, .151f),
                new(3.212f, -.273f, -3.618f, .037f, .114f), new(3.73f, -.7f, -3.56f, .021f, .1f),
                new(3.79f, -.75f, -3.55f, .019f, .099f), new(3.926f, -.86f, -3.53f, .013f, .098f),
                new(4.12f, -1.022f, -3.503f, .006f, .097f), new(4.374f, -1.234f, -3.461f, -.004f, .092f),
                new(5.068f, -1.814f, -3.361f, -.027f, .073f), new(5.32f, -2.024f, -3.284f, -.024f, .059f),
                new(5.387f, -2.112f, -3.205f, .012f, .043f)
            ];
            var wing = plan.Select(r => r.Foil(side)).ToArray();
            p.Loft(wing, (r, i) => r switch
            {
                4 => Joint,
                7 or 10 or 13 => team,
                9 => Ivory,
                _ when i is 0 or 23 => Sky,
                _ when i >= 13 => Sky,
                _ when i is >= 9 and <= 12 => Slate,
                _ when r < 3 || (r < 6 && i < 5) || (r > 10 && i >= 6) => Slate,
                _ => Grey
            });
            // Surface joints follow the changing thickness and sweep at each station.
            for (int j = 3; j < wing.Length - 2; j++)
            {
                p.Rod(Joint, wing[j][8], wing[j + 1][8], .009f, 5);
                p.Rod(Slate, wing[j][3], wing[j + 1][3], .006f, 5);
            }
            windows.Rod(side > 0 ? new("69d2b6") : Red, new(-2.2f, .012f, 5.379f * side),
                new(-2.396f, .012f, 5.379f * side), .044f, 9);
        }

        private static Mesh Tail(int side, Color team)
        {
            Parts tail = new();
            Plan[] plan =
            [
                new(.78f, -3.69f, -6.21f, -.036f, .107f), new(1.33f, -4.042f, -6.25f, -.066f, .09f),
                new(2.426f, -4.894f, -6.39f, -.178f, .067f), new(2.528f, -4.973f, -6.406f, -.188f, .063f),
                new(2.929f, -5.293f, -6.446f, -.226f, .052f), new(2.997f, -5.38f, -6.408f, -.235f, .039f)
            ];
            tail.Loft(plan.Select(r => r.Foil(side).Select(v => v - JetPivot).ToArray()).ToArray(),
                (r, i) => r == 2 ? team : i >= 12 ? Sky : i is 0 or 1 ? Grey : Slate);
            return tail.Mesh();
        }

        private static void Fin(Parts p, Color team, int side)
        {
            // Swept painted fins carry a split chevron on the outside of both tails.
            Vector3 At(float t, float u, float trim)
            {
                float front = Mathf.Lerp(-2.858f, -5.03f, t);
                float back = Mathf.Lerp(-5.612f, -5.955f, t);
                return new(Mathf.Lerp(front, back, u), .214f + 2.445f * t,
                    side * (.956f + .749f * t + trim * (.098f - t * .064f)));
            }
            Vector3[] Slice(float t) => [At(t, 0, 0), At(t, .14f, 1), At(t, .76f, 1),
                At(t, 1, .2f), At(t, 1, -.2f), At(t, .76f, -1), At(t, .14f, -1)];
            p.Loft([Slice(0), Slice(.31f), Slice(.79f), Slice(.82f), Slice(.96f), Slice(1)],
                (r, i) => r switch
                {
                    2 => Ivory, 3 => team, 4 => Slate,
                    _ => i is 2 or 3 or 4 ? Joint : i is 0 or 6 ? Sky : Slate
                }, false);
            var outwards = Vector3.Back * side;
            foreach (float h in new[] { .39f, .51f })
            {
                p.Quad(Ivory, At(h, .66f, 1.049f), At(h + .08f, .66f, 1.049f),
                    At(h + .15f, .245f, 1.049f), At(h + .07f, .245f, 1.049f), outwards);
            }
        }

        private static void Fairing(Parts p, Color team, int side)
        {
            float edge = JetAft.Z;
            float z = edge * side;
            Vector3[] Ring(float x, float y, float w, float h, float span) => Section(x, y, w, h, span * side);
            p.Loft([
                Ring(-5.827f, -.133f, .513f, .511f, edge), Ring(-5.69f, -.12f, .57f, .559f, .742f),
                Ring(-5.63f, -.116f, .579f, .576f, .751f), Ring(-4.53f, -.088f, .668f, .668f, .869f),
                Ring(-3.21f, -.083f, .695f, .716f, .895f), Ring(-1.974f, -.108f, .698f, .753f, .923f),
                Ring(-.67f, -.182f, .685f, .732f, .959f), Ring(.24f, -.275f, .598f, .656f, 1.03f),
                Ring(1.045f, -.292f, .532f, .591f, 1.081f), Ring(1.192f, -.28f, .494f, .544f, 1.072f),
                Ring(1.29f, -.276f, .477f, .529f, 1.07f)
            ], (r, i) => r switch
            {
                0 => Metal, 1 => Joint, 8 => team, 9 => Grey,
                _ when i is >= 8 and <= 19 => Sky,
                _ when r < 4 => Slate,
                _ => Grey
            });
            p.Loft([Ring(1.294f, -.275f, .43f, .489f, 1.07f), Ring(1.319f, -.277f, .412f, .47f, 1.07f)],
                (_, _) => Black);
            p.Rod(Joint, new(1.325f, -.684f, side * 1.099f), new(1.325f, .072f, side * 1.12f), .023f, 6);
            p.Loft([Section(-5.773f, -.133f, .542f, .542f, z), Section(-5.99f, -.133f, .516f, .516f, z),
                Section(-6.047f, -.133f, .515f, .515f, z), Section(-6.26f, -.133f, .449f, .449f, z),
                Section(-6.279f, -.133f, .444f, .444f, z)], (r, i) => r switch
                {
                    1 => Alloy, 3 => Joint, _ => i % 2 == 0 ? Metal : Dark
                }, false);
            p.Rod(Black, new(-6.28f, -.133f, z), new(-6.286f, -.133f, z), .394f, 28);
        }

        private static void Glow(Parts light)
        {
            static Vector3 Arc(int k, float radius) => Vector3.Up.Rotated(Vector3.Right, k * Mathf.Tau / 28) * radius;
            for (int i = 0; i < 28; i++)
            {
                light.Quad(i % 2 == 0 ? Amber : new("bb6128"), Arc(i, .19f), Arc(i, .327f),
                    Arc(i + 1, .327f), Arc(i + 1, .19f), Vector3.Left);
            }
        }

        private static void Silhouette(Parts p, Color team)
        {
            p.Loft([Section(-6.12f, 0, 1.16f, .46f, samples: 6), Section(-1, 0, 1.52f, .752f, samples: 6),
                Section(2.7f, .121f, .72f, .87f, samples: 6), Section(7, -.182f, .045f, .047f, samples: 6)],
                (_, _) => Grey);
            foreach (int side in Sides)
            {
                Vector3[] Strip(float span, float lead, float back) =>
                    [new(lead, 0, span * side), new((lead + back) * .5f, .112f, span * side),
                        new(back, 0, span * side), new((lead + back) * .5f, -.111f, span * side)];
                p.Loft([Strip(.54f, 2.91f, -4.09f), Strip(4.1f, -1.03f, -3.49f),
                    Strip(5.37f, -2.11f, -3.26f)], (r, _) => r == 0 ? Grey : team, false);
                p.Loft([Strip(.95f, -3.8f, -6.22f), Strip(2.97f, -5.36f, -6.44f)], (_, _) => Slate, false);
                p.Panel(team, side * 1.23f, .12f,
                    [new(-5.61f, .1f), new(-2.86f, .1f), new(-5.03f, 2.64f), new(-5.95f, 2.64f)]);
            }
        }
    }
}
