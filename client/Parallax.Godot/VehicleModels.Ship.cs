using System.Runtime.CompilerServices;
using Godot;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    // The board owns the waterline and heading. All motion here is local to the visible model.
    internal static Node3D Ship(Color team, Archipelago terrain, ShaderMaterial paint, ShaderMaterial glass)
    {
        var collection = ShipArt.Cache.GetOrCreateValue(terrain.Grain);
        if (!collection.TryGetValue(team, out var kit)) collection.Add(team, kit = ShipArt.Build(team));
        var root = new Node3D { Name = "CoastalShip" };
        var hull = new Node3D { Name = "FloatingBody" };
        root.AddChild(hull);
        var pennant = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = kit.Fabric, InstanceCount = ShipArt.Panels
        };
        hull.AddChild(new MultiMeshInstance3D
        {
            Name = "Ensign", Multimesh = pennant, MaterialOverride = paint, VisibilityRangeEnd = 245,
            CustomAabb = new Aabb(-5.6f, 8.6f, -1.8f, 3.4f, 3.5f, 3.6f)
        });

        // Use the same center at the distance boundary so the two silhouettes change together.
        var bounds = kit.Hull.GetAabb().Grow(.32f);
        void Part(string name, Mesh mesh, ShaderMaterial material, float near, float far)
        {
            hull.AddChild(new MeshInstance3D
            {
                Name = name, Mesh = mesh, MaterialOverride = material, CustomAabb = bounds,
                VisibilityRangeBegin = near, VisibilityRangeEnd = far,
                CastShadow = near > 0 ? GeometryInstance3D.ShadowCastingSetting.Off
                    : GeometryInstance3D.ShadowCastingSetting.On
            });
        }
        Part("Hull", kit.Hull, paint, 0, 510);
        Part("Windows", kit.Windows, glass, 0, 510);
        Part("DeckFittings", kit.Detail, paint, 0, 185);
        Part("DistantHull", kit.Far, paint, 510, 0);
        SailShip(root, 0, 0, 0);
        return root;
    }

    internal static void SailShip(Node3D model, float turn, float speed, double seconds)
    {
        var body = model.GetChild<Node3D>(0);
        float t = (float)seconds;
        float phase = model.Position.X * .033f + model.Position.Z * .057f;
        float swell = Mathf.Sin(1.14f * t + phase);
        float ripple = Mathf.Sin(1.83f * t - phase * .74f);
        float lean = .018f * Mathf.Sin(.87f * t + phase) + .005f * ripple - .052f * turn;
        float trim = .007f * swell - .004f * ripple + .014f * speed;
        body.Position = Vector3.Up * (.083f * swell + .021f * ripple);
        body.Rotation = new(lean, 0, trim);

        // Hinged cloth strips meet at their edges, with the travelling wave growing at the free end.
        // No frame-to-frame state: seeking to a tick reproduces the same cloth and hull pose.
        var cloth = body.GetChild<MultiMeshInstance3D>(0).Multimesh;
        var seam = new Vector3(-2.73f, 10.47f, 0);
        float gust = .38f * Mathf.Sin(.72f * t + phase) - .23f * turn;
        for (int i = 0; i < ShipArt.Panels; i++)
        {
            float u = (i + .5f) / ShipArt.Panels;
            float angle = gust + (.13f + .36f * u) * Mathf.Sin(6.8f * t + phase - u * 7.9f);
            float droop = (.21f - .17f * speed) * u + .057f * Mathf.Sin(5.61f * t - u * 5);
            var side = new Basis(Vector3.Up, angle).X;
            // A shear keeps the two vertical hems parallel, even when the cloth droops.
            var basis = new Basis(side + Vector3.Up * droop, Vector3.Up, side.Cross(Vector3.Up));
            cloth.SetInstanceTransform(i, new Transform3D(basis, seam));
            seam -= basis.X * ShipArt.PanelWidth;
        }
    }

    private static class ShipArt
    {
        internal const int Panels = 8;
        internal const float PanelWidth = .27f;
        internal sealed record Geometry(Mesh Hull, Mesh Windows, Mesh Detail, Mesh Far, Mesh Fabric);
        internal static readonly ConditionalWeakTable<Texture2D, Dictionary<Color, Geometry>> Cache = new();
        private static readonly Color Haze = new("86969d"), Light = new("abb7b9"), Steel = new("5c707b"),
            Seam = new("323e44"), Slate = new("455761"), White = new("dddeda"), Black = new("1d272d"),
            Bronze = new("8c533e"), Pane = new("294961"), Walk = new("65747a");

        // Half-beams and sheer heights, from the low squared stern to a high raked stem.
        private static readonly (float X, float W, float Y)[] Stations =
        [
            (-12.6f, 2.72f, 2.23f), (-10.2f, 3.01f, 2.28f), (-7.5f, 3.21f, 2.31f),
            (-4.8f, 3.3f, 2.34f), (-2.1f, 3.35f, 2.35f), (.7f, 3.35f, 2.37f),
            (3.5f, 3.29f, 2.41f), (5.6f, 3.14f, 2.46f), (8.4f, 2.73f, 2.61f),
            (10.8f, 2.05f, 2.86f), (12.9f, 1.02f, 3.16f), (14.4f, .065f, 3.43f)
        ];

        internal static Geometry Build(Color team)
        {
            Parts hull = new(), windows = new(), fittings = new(), far = new(), cloth = new();
            Shell(hull, fittings, team);
            Bridge(hull, windows, fittings, team);
            DeckWork(hull, fittings, team);
            UpperWorks(hull, fittings, team);
            // Keep the high bow, raked windows and mast legible even from above the islands.
            far.Loft(Stations.Where((_, i) => i is 0 or 3 or 6 or 9 or 11).Select(s => new Vector3[]
            {
                new(s.X, s.Y, s.W), new(s.X, -.43f, .79f * s.W), new(s.X, -1.2f, 0),
                new(s.X, -.43f, -.79f * s.W), new(s.X, s.Y, -s.W)
            }).ToArray(), (_, i) => i switch { 0 or 3 => Haze, 4 => Walk, _ => Seam }, false);
            far.Panel(Haze, 0, 4.74f, [new(-6.35f, 2.22f), new(7.23f, 2.22f),
                new(4.45f, 4.88f), new(-5.18f, 4.88f)]);
            far.Box(Pane, new(1.7f, 5.44f, 0), new(6.34f, 1.27f, 4.62f));
            far.Box(team, new(1.7f, 6.16f, 0), new(6.5f, .32f, 4.86f));
            far.Panel(Steel, 0, 1.54f, [new(-3.41f, 4.69f), new(.79f, 4.69f),
                new(-1.93f, 9.46f), new(-2.97f, 9.46f)]);
            far.Box(Seam, new(-2.6f, 10.59f, 0), new(.22f, 2.33f, .21f));
            cloth.Box(team, new(-PanelWidth / 2, 0, 0), new(PanelWidth, .77f, .014f));
            foreach (int s in Sides)
                cloth.Box(White, new(-PanelWidth / 2, s * .445f, 0), new(PanelWidth, .12f, .014f));
            return new(hull.Mesh(), windows.Mesh(), fittings.Mesh(), far.Mesh(), cloth.Mesh());
        }

        private static void Shell(Parts main, Parts detail, Color team)
        {
            static Vector3[] Section((float X, float W, float Y) s)
            {
                var (x, w, y) = s;
                float rake = Mathf.Max(0, x - 8.4f) * .20f;
                // Vertical upper plating, a narrow rubbing edge, two chines and the submerged keel.
                Vector3[] half = [
                    new(x, y, w * .968f), new(x, y - .091f, w), new(x, y - .19f, w),
                    new(x, y - .258f, w * .989f), new(x, .71f, w * .989f),
                    new(x - .59f * rake, .41f, w * .942f), new(x - rake, .115f, w * .887f),
                    new(x - rake, -.31f, w * .815f), new(x - rake, -.92f, w * .53f)
                ];
                return [.. half, new(x - rake, -1.29f, 0), .. half.Reverse().Select(v => new Vector3(v.X, v.Y, -v.Z))];
            }
            var shell = Stations.Select(Section).ToArray();
            static Color Plating(int i) => i switch
            {
                0 or 17 => Light, 1 or 16 => Seam, 2 or 15 => Steel, 3 or 14 => Haze,
                4 or 13 => Steel, 5 or 12 => Slate, 6 or 11 => Black, 18 => Walk, _ => Bronze
            };
            // Continue the colour bands across the transom instead of pinching them to a single point.
            for (int i = 0; i < 19; i++)
            {
                int j = (i + 1) % 19;
                Vector3 outward = i == 18 ? Vector3.Up : i < 9 ? Vector3.Back : Vector3.Forward;
                for (int h = 1; h < shell.Length; h++)
                    main.Quad(Plating(i), shell[h - 1][i], shell[h - 1][j], shell[h][j], shell[h][i], outward);
                if (i >= 9) continue;
                main.Quad(Plating(i), shell[0][i], shell[0][j], shell[0][18 - j], shell[0][18 - i], Vector3.Left);
                main.Quad(Plating(i), shell[^1][i], shell[^1][j], shell[^1][18 - j], shell[^1][18 - i], Vector3.Right);
            }
            main.Box(Slate, new(-12.629f, 1.303f, 0), new(.068f, 1.177f, 4.628f));
            main.Box(Haze, new(-12.671f, 1.30f, 0), new(.041f, 1.038f, 4.484f));
            foreach (int s in Sides)
            {
                detail.Box(team, new(-12.702f, 1.412f, s * 1.332f), new(.028f, .187f, 1.806f));
                detail.Box(Seam, new(-12.704f, 1.112f, s * 1.821f), new(.032f, .16f, .332f));
                // A diagonal squadron band and the class stencil hug the angled plating.
                void Paint(int index, Color color, float x0, float y0, float x1, float y1, float slant = 0)
                {
                    var a = Stations[index]; var b = Stations[index + 1];
                    Vector3 Point(float x, float y) => new(x, y, s * (.989f *
                        Mathf.Lerp(a.W, b.W, (x - a.X) / (b.X - a.X)) + .016f));
                    detail.Quad(color, Point(x0, y0), Point(x1, y0), Point(x1 + slant, y1),
                        Point(x0 + slant, y1), Vector3.Back * s);
                }
                Paint(1, team, -9.85f, .72f, -8.87f, 2.021f, .61f);
                Paint(1, White, -8.75f, .72f, -8.57f, 2.021f, .61f);
                void Digit(float x, float y, float w, float h, float lean = 0)
                {
                    float start = 7 + s * x;
                    Paint(7, White, start, y, start + s * w, y + h, lean * s);
                }
                Digit(-.922f, 1.866f, .816f, .139f);
                Digit(-.245f, 1.504f, .139f, .362f);
                Digit(-.922f, 1.365f, .816f, .139f);
                Digit(-.922f, 1.004f, .139f, .361f);
                Digit(-.922f, .865f, .816f, .139f);
                Digit(.106f, 1.866f, .816f, .139f);
                Digit(.287f, .865f, .145f, 1.001f, .49f);
                Vector3? prior = null;
                foreach (var (x, w, y) in Stations)
                {
                    var foot = new Vector3(x, y - .026f, s * Mathf.Max(0, w * .968f - .108f));
                    if (prior is Vector3 previous)
                    {
                        var mid = previous.Lerp(foot, .5f);
                        detail.Rod(Steel, mid, mid + Vector3.Up * .85f, .024f, 6);
                        foreach (float h in new[] { .421f, .852f })
                            detail.Rod(h > .5f ? Light : Steel, previous + Vector3.Up * h,
                                foot + Vector3.Up * h, h > .5f ? .024f : .013f, 6);
                    }
                    if (foot.Z != 0 || s < 0)
                        detail.Rod(Steel, foot, foot + Vector3.Up * .858f, .026f, 6);
                    prior = foot;
                }
            }
        }

        // Octagonal deckhouse sections with cut corners and an overhanging bridge roof.
        private static Vector3[] Floor(float y, float aft, float forward, float w, float cut) =>
        [
            new(aft + cut, y, w), new(forward - cut, y, w), new(forward, y, w - cut),
            new(forward, y, -w + cut), new(forward - cut, y, -w), new(aft + cut, y, -w),
            new(aft, y, -w + cut), new(aft, y, w - cut)
        ];

        private static void Bridge(Parts p, Parts glass, Parts d, Color team)
        {
            p.Loft([Floor(2.21f, -6.63f, 7.14f, 2.626f, .74f), Floor(3.86f, -6.1f, 5.55f, 2.37f, .68f),
                Floor(4.02f, -6.03f, 5.42f, 2.349f, .68f), Floor(4.71f, -5.61f, 4.77f, 2.185f, .62f)],
                (j, _) => j == 1 ? team : j == 0 ? Haze : Light, false);
            p.Loft([Floor(4.67f, -1.57f, 4.74f, 2.16f, .62f), Floor(4.93f, -1.48f, 4.63f, 2.14f, .62f)],
                (_, _) => Steel, false);
            var sill = Floor(4.92f, -1.39f, 4.51f, 2.106f, .63f);
            var crown = Floor(6.04f, -1.55f, 4.98f, 2.30f, .63f);
            glass.Loft([sill, crown], (_, _) => Pane, false);
            p.Loft([Floor(6.023f, -1.77f, 5.19f, 2.53f, .71f), Floor(6.118f, -1.77f, 5.19f, 2.53f, .71f),
                Floor(6.309f, -1.62f, 5.02f, 2.42f, .68f)], (j, _) => j == 0 ? Seam : Haze, false);
            var aftFace = new Basis(Vector3.Back, -.311f);
            d.Box(Seam, new(-6.342f, 3.192f, 0), new(.075f, 1.792f, 1.076f), aftFace);
            d.Box(Light, new(-6.391f, 3.192f, 0), new(.05f, 1.705f, .94f), aftFace);
            glass.Box(Pane, new(-6.327f, 3.474f, 0), new(.042f, .51f, .519f), aftFace);
            d.Box(Seam, new(-6.519f, 2.994f, .264f), new(.078f, .063f, .202f), aftFace);
            for (int i = 0; i < 8; i++)
            {
                int count = i is 0 or 4 ? 5 : i is 2 or 6 ? 3 : 1;
                for (int j = 0; j < count; j++)
                {
                    int next = (i + 1) % 8;
                    float f = j / (float)count;
                    var a = sill[i].Lerp(sill[next], f);
                    var b = crown[i].Lerp(crown[next], f);
                    p.Rod(j == 0 ? Haze : Steel, a, b, j == 0 ? .094f : .055f, 6);
                    if (i == 2)
                    {
                        var foot = a + Vector3.Right * .087f;
                        d.Rod(Black, foot, foot + new Vector3(.27f, .62f, -.45f), .016f, 6);
                        d.Rod(Black, foot + new Vector3(.08f, .185f, -.45f),
                            foot + new Vector3(.378f, .9f, -.45f), .021f, 6);
                    }
                }
            }
            foreach (int s in Sides)
            {
                var slope = new Basis(Vector3.Right, -.154f * s);
                Vector3 Side(float x, float y, float outboard) =>
                    new(x, y, s * (2.626f - .155f * (y - 2.21f) + outboard));
                // Recessed service doors, anodised trim and a shaded row of rectangular ports.
                d.Box(Slate, Side(-1.87f, 3.18f, .015f), new(1.02f, 1.66f, .058f), slope);
                d.Box(Light, Side(-1.87f, 3.18f, .05f), new(.925f, 1.58f, .035f), slope);
                d.Box(Graphite, Side(-1.87f, 3.6f, .079f), new(.5f, .414f, .036f), slope);
                glass.Box(Pane, Side(-1.87f, 3.6f, .105f), new(.448f, .36f, .027f), slope);
                d.Box(Seam, Side(-1.57f, 3.028f, .105f), new(.156f, .045f, .10f), slope);
                foreach (float x in new[] { -.58f, .45f, 1.48f, 2.51f, 3.54f })
                {
                    d.Box(Seam, Side(x, 3.444f, .015f), new(.714f, .399f, .044f), slope);
                    glass.Box(Pane, Side(x, 3.444f, .044f), new(.65f, .33f, .026f), slope);
                    d.Box(Light, Side(x, 3.637f, .098f), new(.798f, .058f, .172f), slope);
                }
                p.Box(Seam, Side(-4.09f, 3.344f, .018f), new(1.79f, .808f, .042f), slope);
                for (int i = 0; i < 7; i++)
                    d.Box(Steel, Side(-4.09f, 3.02f + i * .105f, .09f), new(1.7f, .043f, .162f), slope);
                MarineRing(d, Side(4.648f, 3.219f, .15f), false, .285f, .084f, Rescue, true);
                p.Box(Steel, new(3.61f, 6.367f, s * 2.12f), new(.77f, .126f, .38f));
                glass.Box(s < 0 ? Red : new Color("559b64"), new(3.722f, 6.504f, 2.14f * s), new(.435f, .17f, .26f));
            }
        }

        private static void DeckWork(Parts p, Parts d, Color team)
        {
            // Painted drill circle on the stern and a pair of flush covers on the raised foredeck.
            p.Box(Slate, new(-9.62f, 2.282f, 0), new(5.22f, .12f, 4.73f));
            for (int i = 0; i < 36; i++)
            {
                float angle = i * Mathf.Tau / 36;
                var along = new Basis(Vector3.Up, angle);
                d.Box(White, new Vector3(-9.62f, 2.35f, 0) + along.X * 1.954f, new(.099f, .012f, .35f), along);
            }
            d.Box(team, new(-9.62f, 2.35f, 0), new(.46f, .012f, 2.69f));
            var bowSlope = new Basis(Vector3.Back, .10f);
            p.Box(Seam, new(9.23f, 2.722f, 0), new(3.13f, .19f, 2.28f), bowSlope);
            foreach (int s in Sides)
            {
                d.Box(White, new(-9.62f + s * .89f, 2.35f, 0), new(1.31f, .012f, .105f));
                p.Box(Haze, new(9.21f, 2.841f, s * .56f), new(2.986f, .102f, 1.07f), bowSlope);
                d.Box(Light, new(9.16f, 2.897f, s * .86f), new(2.56f, .046f, .069f), bowSlope);
                d.Rod(Steel, new(-12.571f, 2.219f, s * .47f), new(-12.571f, 3.055f, s * .47f), .028f, 6);
                foreach (float y in new[] { 2.63f, 3.055f })
                    d.Rod(Steel, new(-12.57f, y, s * .47f), new(-12.57f, y, s * 2.53f), .026f, 6);
                d.Rod(Light, new(-12.76f, .29f, s * .35f), new(-12.76f, 2.21f, s * .35f), .046f, 7);
                d.Rod(Light, new(-12.76f, 2.21f, s * .35f), new(-12.46f, 2.214f, s * .35f), .047f, 7);
                foreach (var (x, y, z) in new[] { (-11.7f, 2.248f, 2.45f), (11.35f, 2.941f, 1.16f) })
                {
                    d.Box(Seam, new(x, y, s * z), new(.76f, .134f, .328f));
                    foreach (int k in Sides)
                    {
                        var foot = new Vector3(x + k * .19f, y, s * z);
                        d.Rod(Steel, foot, foot + Vector3.Up * .329f, .088f, 8);
                        d.Rod(Seam, foot + Vector3.Up * .327f, foot + Vector3.Up * .362f, .117f, 8);
                    }
                }
                // Rounded ivory canisters on dark cradles break up the aft roofline.
                foreach (float x in new[] { -5.08f, -3.69f })
                {
                    float z = 1.646f * s;
                    p.Box(Seam, new(x, 4.828f, z), new(1.19f, .27f, .539f));
                    p.Rod(White, new(x - .585f, 5.079f, z), new(x + .585f, 5.079f, z), .285f, 12);
                    foreach (int k in Sides)
                        d.Rod(Steel, new(x + .35f * k, 5.079f, z), new(x + .406f * k, 5.079f, z), .30f, 12);
                }
            }
            for (int i = 0; i < 7; i++)
                d.Rod(Steel, new(-12.76f, .374f + .293f * i, -.35f),
                    new(-12.76f, .374f + .293f * i, .35f), .032f, 7);
        }

        private static void UpperWorks(Parts p, Parts d, Color team)
        {
            p.Loft([Floor(4.62f, -3.04f, .83f, 1.227f, .36f), Floor(6.46f, -3.11f, .12f, 1.067f, .29f),
                Floor(8.95f, -3.04f, -1.37f, .66f, .197f), Floor(9.32f, -3.05f, -1.58f, .641f, .197f)],
                (j, _) => j == 2 ? Seam : j == 1 ? Haze : Steel, false);
            p.Loft([Floor(4.65f, -5.24f, -3.57f, .91f, .182f), Floor(6.44f, -5.49f, -4.03f, .792f, .184f),
                Floor(6.89f, -5.57f, -4.2f, .717f, .175f)], (j, _) => j == 1 ? Black : Slate, false);
            p.Rod(Seam, new(-2.646f, 9.22f, 0), new(-2.646f, 11.66f, 0), .084f, 9);
            p.Rod(Light, new(-2.646f, 11.61f, 0), new(-2.646f, 11.8f, 0), .124f, 9);
            p.Box(Haze, new(-2.25f, 9.34f, 0), new(.53f, .158f, 3.92f));
            p.Box(team, new(.944f, 6.343f, 0), new(1.42f, .084f, 4.718f));
            p.Box(Slate, new(2.178f, 6.437f, 0), new(1.109f, .264f, 1.153f));
            p.Box(Light, new(2.178f, 6.606f, 0), new(1.15f, .095f, 1.18f));
            foreach (int s in Sides)
            {
                d.Rod(Steel, new(-2.21f, 8.427f, .61f * s), new(-2.21f, 9.329f, 1.67f * s), .051f, 6);
                p.Rod(Seam, new(-2.25f, 9.36f, 1.77f * s), new(-2.25f, 10.58f, s * 1.815f), .042f, 7);
                d.Rod(Light, new(-2.25f, 9.37f, .946f * s), new(-2.25f, 9.758f, .946f * s), .105f, 8);
                d.Rod(Seam, new(-2.17f, 8.929f, .595f * s), new(-5.263f, 6.42f, .813f * s), .014f, 6);
                d.Rod(Seam, new(-2.17f, 8.929f, .595f * s), new(2.35f, 6.36f, s * 1.384f), .014f, 6);
                d.Box(Haze, new(2.35f, 6.374f, s * 1.384f), new(.251f, .17f, .25f));
                d.Rod(Light, new(-3.26f, 4.77f, .298f * s), new(-3.26f, 8.989f, .298f * s), .03f, 6);
                foreach (float y in new[] { 4.89f, 6.62f, 8.846f })
                    d.Rod(Steel, new(-3.26f, y, .298f * s), new(-2.993f, y, .298f * s), .031f, 6);
            }
            for (int i = 0; i < 14; i++)
                d.Rod(Steel, new(-3.26f, 4.83f + .302f * i, -.298f), new(-3.26f, 4.83f + .302f * i, .298f), .022f, 6);
        }
    }
}
