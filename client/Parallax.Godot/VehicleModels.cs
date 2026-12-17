using Godot;

namespace Parallax.Client;

/// <summary>Local metre-scale display models. Both face +X. No collision or simulation nodes.</summary>
internal static partial class VehicleModels
{
    private static readonly Color Rubber = new("252625"), Graphite = new("363933"), Alloy = new("a1a196"),
        Sage = new("777b5e"), Olive = new("565c46"), Sand = new("c1ad85"), Ivory = new("e6dfca"), Flap = new("cec6af"),
        Glass = new("294959"), Lamp = new("ffe9b4"), Amber = new("e19734"), Red = new("b43525");
    private const float Radius = .427f;
    private const float BoomSpan = 1.966f;
    private static readonly int[] Sides = [-1, 1];

    public static Node3D Create(bool airborne, Color team, Texture2D grain)
    {
        var root = new Node3D { Name = airborne ? "SurveyVTOL" : "SurveyTruck" };
        Parts paint = new(), glazing = new();
        ShaderMaterial Surface(bool glass = false, bool wheels = false)
        {
            var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Brushwork.gdshader") };
            material.SetShaderParameter("grain", grain);
            material.SetShaderParameter("glass", glass);
            material.SetShaderParameter("wheels", wheels);
            material.SetShaderParameter("field_detail", true);
            material.SetShaderParameter("road", !airborne);
            return material;
        }
        if (airborne) Aircraft(paint, glazing, team);
        else Truck(paint, glazing, team);
        var moving = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = airborne ? Rotor().Mesh() : Wheel().Mesh(), InstanceCount = airborne ? 4 : 5
        };
        // The spare is a fixed fifth instance, with its hub facing the rear of the truck.
        if (!airborne)
            moving.SetInstanceTransform(4, new Transform3D(new Basis(Vector3.Up, -Mathf.Pi / 2),
                new(-2.364f, 1.286f, -.183f)));
        var finish = Surface();
        root.AddChild(new MultiMeshInstance3D
        {
            Name = airborne ? "Rotors" : "Wheels", Multimesh = moving,
            MaterialOverride = airborne ? finish : Surface(wheels: true)
        });
        Animate(root, airborne, 0, 0);
        root.AddChild(new MeshInstance3D { Name = "Body", Mesh = paint.Mesh(), MaterialOverride = finish });
        root.AddChild(new MeshInstance3D { Name = "Glass", Mesh = glazing.Mesh(), MaterialOverride = Surface(glass: true) });
        return root;
    }

    // Absolute display time and travel make pauses and seeks independent of render frequency.
    public static void Animate(Node3D model, bool airborne, float signedDistance, double seconds)
    {
        var instances = model.GetChild<MultiMeshInstance3D>(0).Multimesh;
        int i = 0;
        if (airborne)
        {
            float angle = (float)(seconds * 4.17 % 1 * Math.Tau);
            foreach (int side in Sides)
            foreach (int end in Sides)
            {
                var spin = new Basis(Vector3.Up, side * end * angle + .39f * side + .53f * end);
                instances.SetInstanceTransform(i++, new Transform3D(spin, RotorCenter(side, end)));
            }
            return;
        }
        var turn = new Basis(Vector3.Back, -signedDistance / Radius);
        foreach (int side in Sides)
        {
            var basis = side == 1 ? turn : turn * new Basis(Vector3.Up, Mathf.Pi);
            foreach (int axle in Sides)
                instances.SetInstanceTransform(i++, new Transform3D(basis, new(1.41f * axle, Radius, side * .853f)));
        }
    }

    private static Vector3 RotorCenter(int side, int end) => new(1.34f * end - .056f, .394f, side * BoomSpan);

    private static Parts Rotor()
    {
        Parts p = new();
        for (int blade = 0; blade < 3; blade++)
        {
            var rotation = new Basis(Vector3.Up, blade * Mathf.Tau / 3);
            Vector3[] Blade(float radial, float sweep, float width)
            {
                var section = new Vector3[10];
                for (int i = 0; i < section.Length; i++)
                {
                    float angle = Mathf.Tau * i / section.Length;
                    float z = width * Mathf.Sin(angle);
                    section[i] = rotation * new Vector3(radial, .016f * Mathf.Cos(angle) + .22f * z, sweep + z);
                }
                return section;
            }
            p.Loft([Blade(.06f, 0, .038f), Blade(.245f, 0, .076f), Blade(.644f, .023f, .059f),
                Blade(.736f, .049f, .049f), Blade(.801f, .078f, .037f), Blade(.834f, .095f, .019f)],
                (r, _) => r == 3 ? Ivory : Graphite);
        }
        p.Rod(Graphite, new(0, -.04f, 0), new(0, .024f, 0), .111f, 18);
        p.Rod(Alloy, new(0, .024f, 0), new(0, .053f, 0), .073f, 18);
        return p;
    }

    private static void Aircraft(Parts p, Parts glass, Color team)
    {
        static Vector3[] Hull(float x, float y, float halfWidth, float halfHeight)
        {
            var ring = new Vector3[32];
            for (int i = 0; i < ring.Length; i++)
            {
                float angle = i * Mathf.Tau / ring.Length;
                ring[i] = new(x, y + Mathf.Cos(angle) * halfHeight, Mathf.Sin(angle) * halfWidth);
            }
            return ring;
        }
        p.Loft([
            Hull(-3.08f, .185f, .036f, .04f), Hull(-2.82f, .17f, .066f, .082f),
            Hull(-2.15f, .143f, .093f, .11f), Hull(-1.62f, .112f, .125f, .148f),
            Hull(-1.51f, .104f, .136f, .155f), Hull(-1.46f, .099f, .142f, .161f),
            Hull(-1.17f, .065f, .186f, .19f), Hull(-.48f, 0, .291f, .296f),
            Hull(.03f, -.021f, .361f, .351f), Hull(.63f, -.034f, .394f, .379f),
            Hull(1.14f, -.035f, .362f, .342f), Hull(1.58f, -.04f, .298f, .285f),
            Hull(1.884f, -.03f, .218f, .205f), Hull(2.06f, -.012f, .123f, .126f),
            Hull(2.13f, -.008f, .072f, .078f), Hull(2.155f, 0, .013f, .014f)
        ], (r, i) => r is 3 or 5 or >= 12 ? team : i is >= 10 and <= 21 ? Sage : Ivory);

        // Smoked canopy with embedded window frames and an opaque instrument coaming.
        glass.Loft([
            Hull(-.126f, .262f, .08f, .064f), Hull(.207f, .304f, .257f, .207f),
            Hull(.612f, .309f, .338f, .304f), Hull(.99f, .292f, .328f, .317f),
            Hull(1.227f, .277f, .296f, .276f), Hull(1.492f, .233f, .223f, .177f),
            Hull(1.709f, .182f, .097f, .074f), Hull(1.756f, .171f, .029f, .022f)
        ], (_, i) => i is >= 8 and <= 23 ? Graphite : Glass);
        p.Loft([Hull(.597f, .31f, .345f, .313f), Hull(.634f, .31f, .346f, .317f)], (_, _) => Olive);
        p.Panel(Sage, 0, .074f, [new(-3.051f, .175f), new(-2.234f, .166f),
            new(-2.656f, 1.035f), new(-2.998f, 1.035f)]);
        p.Panel(team, 0, .08f, [new(-3.007f, .756f), new(-2.526f, .756f),
            new(-2.617f, .94f), new(-3.001f, .94f)]);
        p.Box(Graphite, new(-2.93f, .58f, 0), new(.012f, .771f, .085f));
        p.Panel(Olive, 0, .135f, [new(.246f, -.409f), new(.963f, -.419f),
            new(1.325f, -.311f), new(.234f, -.264f)]);
        p.Rod(Rubber, new(.64f, -.373f, -.052f), new(.64f, -.373f, .052f), .142f, 18);

        foreach (int side in Sides)
        {
            // Closed airfoil sections with a cambered upper surface and slightly upturned tips.
            Vector3[] Foil(float span, float x, float y, float chord)
            {
                var ring = new Vector3[32];
                for (int i = 0; i < ring.Length; i++)
                {
                    float angle = i * Mathf.Tau / ring.Length;
                    float t = .5f - .5f * Mathf.Cos(angle);
                    float rise = .078f * Mathf.Sin(angle) * (1 - .67f * t) + .072f * t * (1 - t);
                    ring[i] = new(x - t * chord, y + rise * chord, span * side);
                }
                return ring;
            }
            p.Loft([
                Foil(0, .641f, .013f, 1.462f), Foil(.542f, .63f, .021f, 1.442f),
                Foil(1.48f, .555f, .051f, 1.287f), Foil(2.948f, .243f, .157f, .838f),
                Foil(3.082f, .218f, .169f, .811f), Foil(3.201f, .192f, .182f, .792f),
                Foil(3.899f, .013f, .265f, .639f), Foil(4.274f, -.124f, .328f, .524f),
                Foil(4.411f, -.217f, .422f, .433f), Foil(4.5f, -.436f, .687f, .249f)
            ], (r, i) => r is 3 or 5 or 8 ? team : i is 10 or 21 ? Sand : i is > 10 and < 21 ? Flap : Ivory);
            p.Loft([
                Foil(0, -2.562f, 1.034f, .575f), Foil(.981f, -2.672f, 1.073f, .423f),
                Foil(1.256f, -2.796f, 1.119f, .291f)
            ], (r, _) => r == 0 ? Ivory : team);
            glass.Rod(side > 0 ? new("51b48a") : Red, new(-.257f, .437f, 4.415f * side),
                new(-.325f, .441f, 4.415f * side), .027f);
            p.Rod(Olive, new(.142f, .307f, .234f * side), new(.598f, .304f, .338f * side), .015f);
            p.Rod(Olive, new(.598f, .304f, .338f * side), new(1.084f, .284f, .325f * side), .015f);
            p.Rod(Olive, new(1.084f, .284f, .325f * side), new(1.522f, .237f, .221f * side), .015f);
            // Both pods share a tapered saddle that follows the central wing section.
            var offset = Vector3.Back * (side * BoomSpan);
            Vector3[] Boom(float x, float y, float w, float h) => Hull(x, y, w, h).Select(v => v + offset).ToArray();
            p.Loft([Boom(-1.539f, .124f, .075f, .064f), Boom(-1.38f, .104f, .125f, .122f),
                Boom(-1.204f, .086f, .084f, .087f), Boom(-.82f, .072f, .068f, .081f),
                Boom(-.589f, .063f, .097f, .117f), Boom(.414f, .08f, .11f, .129f),
                Boom(.622f, .085f, .084f, .094f), Boom(1.071f, .089f, .075f, .078f),
                Boom(1.28f, .108f, .125f, .123f), Boom(1.438f, .124f, .067f, .055f)],
                (r, _) => r is 0 or 8 ? team : r is 3 or 5 ? Alloy : Graphite);
            foreach (int end in Sides)
            {
                var hub = RotorCenter(side, end);
                p.Rod(Ivory, hub - Vector3.Up * .295f, hub - Vector3.Up * .139f, .144f, 20);
                p.Rod(team, hub - Vector3.Up * .14f, hub - Vector3.Up * .092f, .145f, 20);
                p.Rod(Graphite, hub - Vector3.Up * .093f, hub - Vector3.Up * .031f, .089f, 16);
            }
        }
    }

    private static Parts Wheel()
    {
        Parts p = new();
        void Disc(float z, float length, float radius, Color tint) =>
            p.Rod(tint, new(0, 0, z), new(0, 0, z + length), radius, 28);
        static Vector3[] Sidewall(float z, float radius) => Enumerable.Range(0, 28)
            .Select(i => new Vector3(0, radius, z).Rotated(Vector3.Back, Mathf.Tau * i / 28)).ToArray();
        p.Loft([Sidewall(-.148f, .325f), Sidewall(-.132f, .388f), Sidewall(-.109f, .409f),
            Sidewall(.109f, .409f), Sidewall(.137f, .389f), Sidewall(.158f, .345f),
            Sidewall(.159f, .233f)], (_, _) => Rubber);
        Disc(.155f, .015f, .248f, Alloy);
        Disc(.17f, .009f, .222f, Graphite);
        Disc(.179f, .01f, .161f, Sage);
        Disc(.189f, .016f, .078f, Graphite);
        for (int i = 0; i < 28; i++)
        {
            var turn = new Basis(Vector3.Back, Mathf.Tau * i / 28);
            p.Box(new("343430"), turn * new Vector3(0, Radius - .017f, 0), new(.061f, .034f, .312f),
                turn * new Basis(Vector3.Up, i % 2 == 0 ? .105f : -.105f));
            if (i % 4 != 0) continue;
            p.Box(Alloy, turn * new Vector3(0, .191f, .177f), new(.046f, .083f, .014f), turn);
            p.Rod(Alloy, turn * new Vector3(0, .111f, .187f), turn * new Vector3(0, .111f, .205f), .016f, 6);
        }
        return p;
    }

    private static void Cargo(Parts p, Parts glass)
    {
        // A braced rear rack shields the cab. The spare sits on a short swing-out frame.
        p.Rod(Graphite, new(-1.001f, 1.839f, -.804f), new(-1.001f, 1.839f, .804f), .039f);
        p.Box(Graphite, new(-1.043f, 1.843f, 0), new(.08f, .089f, .544f));
        glass.Box(Red, new(-1.087f, 1.843f, 0), new(.016f, .052f, .425f));
        p.Rod(Graphite, new(-2.149f, 1.286f, -.183f), new(-2.251f, 1.286f, -.183f), .147f, 16);
        p.Rod(Olive, new(-2.182f, .815f, -.604f), new(-2.182f, 1.286f, -.183f), .043f);
        p.Rod(Olive, new(-2.182f, 1.286f, -.183f), new(-2.182f, .815f, .142f), .043f);
        p.Rod(Graphite, new(-2.182f, .811f, -.65f), new(-2.182f, .811f, .163f), .051f);
        p.Rod(Alloy, new(-2.182f, .684f, -.612f), new(-2.182f, .965f, -.612f), .036f);

        // A hard case and a canvas roll sit at different heights, strapped into the bed.
        p.Box(Sand, new(-1.498f, 1.442f, -.383f), new(.894f, .37f, .673f));
        p.Box(Graphite, new(-1.498f, 1.559f, -.383f), new(.917f, .039f, .685f));
        p.Box(Olive, new(-1.498f, 1.614f, -.383f), new(.944f, .087f, .689f));
        p.Box(Olive, new(-1.498f, 1.368f, .383f), new(.905f, .239f, .667f));
        var canvas = new Color("988562");
        p.Rod(canvas, new(-1.929f, 1.639f, .381f), new(-1.069f, 1.639f, .381f), .181f, 18);
        p.Rod(Olive, new(-1.944f, 1.639f, .381f), new(-1.924f, 1.639f, .381f), .139f, 18);
        p.Rod(canvas, new(-1.958f, 1.639f, .381f), new(-1.944f, 1.639f, .381f), .118f, 18);
        p.Rod(Olive, new(-1.971f, 1.639f, .381f), new(-1.958f, 1.639f, .381f), .049f);
        foreach (float x in new[] { -1.753f, -1.233f })
        {
            p.Box(Graphite, new(x, 1.475f, -.383f), new(.048f, .388f, .702f));
            p.Rod(Graphite, new(x - .027f, 1.639f, .381f), new(x + .027f, 1.639f, .381f), .19f, 18);
            p.Box(Graphite, new(x, 1.464f, .558f), new(.054f, .357f, .022f));
            p.Box(Alloy, new(x, 1.578f, .578f), new(.075f, .052f, .024f));
            p.Rod(Graphite, new(x, 1.455f, .77f), new(x, 1.455f, .899f), .025f);
        }
        p.Rod(Olive, new(-1.856f, 1.468f, .838f), new(-1.15f, 1.468f, .838f), .025f);
        p.Rod(Graphite, new(-1.26f, 1.413f, -.841f), new(-1.26f, 1.581f, -.841f), .04f);
        p.Rod(Rubber, new(-1.26f, 1.581f, -.841f), new(-1.354f, 2.466f, -.841f), .011f, 6);
        foreach (int side in Sides)
        {
            float z = side * .791f;
            p.Rod(Graphite, new(-1.001f, 1.403f, z), new(-1.001f, 1.839f, z), .039f);
            p.Rod(Olive, new(-1.362f, 1.407f, z), new(-1.001f, 1.796f, z), .024f);
            p.Box(Graphite, new(-1.032f, 1.851f, z), new(.114f, .137f, .172f));
            glass.Box(Lamp, new(-1.096f, 1.851f, z), new(.021f, .081f, .119f));
            p.Box(Alloy, new(-2.16f, 1.322f, .462f + side * .115f), new(.065f, .066f, .039f));
        }
        p.Rod(Graphite, new(-2.193f, 1.322f, .347f), new(-2.193f, 1.322f, .577f), .024f);
    }

    private static void Truck(Parts p, Parts glass, Color team)
    {
        // Narrow central chassis leaves open wheel wells around the axles.
        p.Box(Graphite, new(0, .545f, 0), new(4.07f, .29f, 1.29f));
        p.Box(Olive, new(0, .81f, 0), new(4.16f, .27f, 1.34f));
        p.Box(Sage, new(0, .785f, 0), new(1.81f, .5f, 1.798f));
        p.Box(Sage, new(0, 1.056f, 0), new(4.255f, .284f, 1.806f));
        p.Box(team, new(0, 1.093f, 0), new(4.26f, .113f, 1.82f));
        p.Box(Ivory, new(0, 1.016f, 0), new(4.26f, .019f, 1.82f));
        foreach (int end in Sides)
        {
            p.Rod(Graphite, new(end * 1.41f, Radius, -.84f), new(end * 1.41f, Radius, .84f), .079f);
            p.Box(Olive, new(end * 2.007f, .78f, 0), new(.26f, .35f, 1.76f));
            p.Box(Graphite, new(end * 2.09f, .626f, 0), new(.32f, .185f, 1.925f));
            p.Box(Alloy, new(end * 2.225f, .618f, 0), new(.052f, .138f, .74f));
        }

        // Raked front and rear glazing, narrow exposed pillars and a contrasting roof.
        p.Panel(Olive, 0, 1.701f, [new(-.92f, 1.18f), new(1.06f, 1.18f),
            new(.565f, 1.878f), new(-.837f, 1.878f)]);
        glass.Quad(Glass, new(1.041f, 1.23f, -.79f), new(1.041f, 1.23f, .79f),
            new(.614f, 1.832f, .73f), new(.614f, 1.832f, -.73f), Vector3.Right);
        glass.Quad(Glass, new(-.923f, 1.285f, -.72f), new(-.923f, 1.285f, .72f),
            new(-.86f, 1.823f, .72f), new(-.86f, 1.823f, -.72f), Vector3.Left);
        p.Panel(Sand, 0, 1.797f, [new(-.913f, 1.865f), new(.664f, 1.865f),
            new(.577f, 1.959f), new(-.84f, 1.959f)]);
        p.Box(team, new(-.13f, 1.962f, 0), new(1.395f, .01f, .452f));
        p.Box(Sage, new(1.557f, 1.203f, 0), new(1.04f, .06f, 1.702f));
        p.Box(team, new(1.557f, 1.236f, 0), new(1.04f, .01f, .452f));
        p.Box(Rubber, new(2.14f, .988f, 0), new(.052f, .391f, 1.026f));
        for (int i = 0; i < 6; i++)
            p.Box(Olive, new(2.17f, .831f + i * .059f, 0), new(.034f, .024f, .966f));

        // Bonnet seams, radiator supports, a raised vent and a dull metal bumper insert.
        p.Box(Graphite, new(1.249f, 1.248f, 0), new(.198f, .018f, .392f));
        for (int i = 0; i < 5; i++)
            p.Box(Olive, new(1.17f + .039f * i, 1.266f, 0), new(.016f, .019f, .367f));
        p.Box(Olive, new(2.055f, 1.217f, 0), new(.075f, .041f, 1.75f));
        p.Box(Graphite, new(2.263f, .624f, 0), new(.025f, .105f, .404f));
        p.Box(Alloy, new(2.278f, .632f, -.107f), new(.008f, .064f, .087f));
        for (int i = 0; i < 4; i++)
            p.Box(Alloy, new(2.278f, .632f, .007f + i * .044f), new(.008f, .058f, .022f));
        p.Box(Sand, new(2.201f, 1.037f, 0), new(.02f, .067f, .142f));
        p.Box(Olive, new(2.213f, 1.037f, 0), new(.009f, .045f, .111f));

        // Rear deck, secured equipment cases and tailgate.
        p.Box(Olive, new(-1.535f, 1.222f, 0), new(1.182f, .06f, 1.778f));
        p.Box(Sage, new(-2.065f, 1.29f, 0), new(.136f, .259f, 1.806f));
        p.Box(Olive, new(-2.077f, 1.42f, 0), new(.154f, .036f, 1.809f));
        p.Box(Graphite, new(-2.151f, .842f, .422f), new(.043f, .168f, .441f));
        p.Box(Sand, new(-2.175f, .842f, .422f), new(.01f, .116f, .395f));
        Cargo(p, glass);
        foreach (int side in Sides)
        {
            float s = side;
            p.Box(Rubber, new(1.563f, 1.226f, s * .665f), new(.886f, .022f, .014f));
            p.Box(Graphite, new(2.192f, .99f, s * .455f), new(.038f, .36f, .026f));
            p.Box(Olive, new(2.208f, .65f, s * .66f), new(.108f, .132f, .20f));
            glass.Box(Ivory, new(2.269f, .657f, s * .66f), new(.017f, .065f, .136f));
            p.Box(Rubber, new(1.034f, 1.225f, s * .40f), new(.032f, .036f, .792f));
            p.Rod(Graphite, new(1.042f, 1.232f, s * .794f), new(.612f, 1.832f, s * .735f), .018f, 7);
            p.Box(Rubber, new(-.105f, 1.246f, s * .861f), new(1.606f,.029f,.035f));
            p.Box(Olive, new(-.539f, 1.175f, s * .912f), new(.126f,.044f,.022f));
            p.Box(Graphite, new(-.474f,.701f, s * .909f), new(.115f,.133f,.018f));
            p.Box(Alloy, new(-.474f,.703f, s * .922f), new(.074f,.092f,.009f));
            p.Box(Graphite, new(-2.146f, .963f, s * .462f), new(.036f, .053f, .134f));
            p.Box(Olive, new(-2.14f, 1.265f, s * .413f), new(.025f, .076f, .372f));
            p.Box(Graphite, new(-2.133f, 1.037f, s * .776f), new(.036f, .328f, .203f));
            glass.Box(Ivory, new(-2.18f, .934f, s * .777f), new(.02f, .049f, .134f));
            glass.Box(Red, new(-2.253f, .642f, s * .782f), new(.016f, .05f, .113f));
            p.Box(Sage, new(-1.536f, 1.29f, s * .837f), new(1.18f, .259f, .132f));
            p.Box(Graphite, new(-.018f, .486f, s * .905f), new(1.628f, .062f, .189f));
            foreach (int support in Sides)
                p.Box(Graphite, new(.539f * support, .476f, s * .745f), new(.085f, .083f, .378f));
            foreach (int end in Sides)
            {
                float x = 1.41f * end;
                p.Panel(Graphite, s * .875f, .286f, [new(x - .55f, .88f), new(x + .55f, .88f),
                    new(x + .432f, .985f), new(x - .432f, .985f)]);
                foreach (int lip in Sides)
                    p.Rod(Graphite, new(x + lip * .483f, .91f, s * .974f), new(x + lip * .536f, .61f, s * .974f), .043f);
                p.Box(Graphite, new(x - .537f, .471f, s * .85f), new(.031f, .479f, .28f));
            }
            p.Box(Rubber, new(2.144f, 1.026f, s * .707f), new(.055f, .259f, .366f));
            glass.Box(Lamp, new(2.179f, 1.051f, s * .674f), new(.043f, .147f, .227f));
            glass.Box(Amber, new(2.175f, 1.04f, s * .84f), new(.039f, .143f, .068f));
            glass.Box(Red, new(-2.152f, 1.009f, s * .777f), new(.046f, .264f, .153f));
            glass.Box(Amber, new(-2.155f, 1.144f, s * .777f), new(.044f, .055f, .153f));
            glass.Panel(Glass, s * .851f, .011f, [new(-.274f, 1.251f), new(.923f, 1.251f),
                new(.53f, 1.821f), new(-.274f, 1.821f)]);
            glass.Panel(Glass, s * .851f, .011f, [new(-.846f, 1.251f), new(-.363f, 1.251f),
                new(-.363f, 1.821f), new(-.781f, 1.821f)]);
            p.Box(Rubber, new(-.144f, 1.155f, s * .922f), new(.217f, .043f, .033f));
            foreach (float x in new[] { -.308f, .799f })
                p.Box(Olive, new(x, .893f, s * .913f), new(.014f, .587f, .016f));
            p.Rod(Graphite, new(.779f, 1.24f, .829f * s), new(.755f, 1.388f, 1.033f * s), .026f);
            p.Box(Olive, new(.755f, 1.405f, 1.054f * s), new(.091f, .184f, .175f));
            glass.Box(Alloy, new(.706f, 1.405f, 1.054f * s), new(.01f, .151f, .138f));
            p.Rod(Olive, new(-.78f, 2.027f, s * .735f), new(.51f, 2.027f, s * .735f), .034f);
            foreach (float x in new[] { -.682f, .418f })
                p.Box(Graphite, new(x, 1.975f, s * .735f), new(.103f, .113f, .078f));
            p.Rod(Rubber, new(1.023f, 1.268f, .684f * s), new(.952f, 1.369f, .18f * s), .012f);
        }
    }
}
