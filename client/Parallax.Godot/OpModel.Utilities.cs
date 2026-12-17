using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    // One shared surface per rigid socket. The fit excludes seeker children, so a
    // stowed missile never contributes a second antenna to the vehicle.
    internal static void UtilityFit(Node3D model, OpFit fit, Color team, Archipelago stage, string layer)
    {
        int Variant(string family) => fit.Utilities.GetValueOrDefault(family);
        void Attach(Node3D socket, string name, Action<Parts> draw, Transform3D transform, float range)
        {
            var node = (MeshInstance3D)OpKit(fit, stage, team, layer, name, draw);
            node.Transform = transform;
            node.VisibilityRangeEnd = range;
            node.VisibilityRangeEndMargin = 2;
            socket.AddChild(node);
        }
        if (fit.Kind == Kind.Infantry)
        {
            if (Variant("optics") + Variant("night") > 0)
                Attach(model.GetNode<Node3D>("Head"), "HelmetOptics",
                    p => HelmetOptics(p, Variant("optics"), Variant("night")), Transform3D.Identity, 36);
            if (Variant("map") + Variant("relay") + Variant("medical") + Variant("ammo") + Variant("power") > 0)
                Attach(model.GetNode<Node3D>("Body"), "WebbingTools",
                    p => WebbingTools(p, fit), Transform3D.Identity, 42);
            return;
        }

        if (!ServiceModules.Any(fit.Utilities.ContainsKey)) return;
        // The same row of service bays sits across a deck or along an aircraft's
        // dorsal fairing. The tank rail stays aft of the rotating basket.
        (Vector3 at, float span, float width, float height) = fit.Kind switch
        {
            Kind.Tank or Kind.LightTank or Kind.HeavyTank => (new Vector3(-3.177f, 1.628f, 0), 1.06f, .56f, .74f),
            Kind.Four or Kind.Six or Kind.Eight => (new Vector3(-2.66f, 2.393f, 0), 1f, 1f, 1f),
            Kind.Truck or Kind.Transport or Kind.Recovery => (new Vector3(.17f, 1.964f, 0), .64f, 1f, .84f),
            Kind.Warship or Kind.Support => (new Vector3(3.62f, 6.31f, 0), 1.8f, 2.1f, 2.25f),
            Kind.Boat => (new Vector3(-.715f, 2.633f, 0), .77f, .93f, .89f),
            Kind.Sub => (new Vector3(-.702f, .734f, 0), .42f, .72f, .46f),
            Kind.Helicopter => (new Vector3(-3.22f, .96f, 0), .76f, .5f, .52f),
            Kind.Cargo => (new Vector3(5.26f, 1.739f, 0), 1.1f, .92f, .84f),
            Kind.Tilt => (new Vector3(-.36f, .309f, 0), .202f, .25f, .24f),
            Kind.Twin => (new Vector3(-.516f, .853f, 0), .77f, .63f, .54f),
            _ => (new Vector3(-.52f, .849f, 0), .78f, .55f, .53f)
        };
        bool flight = layer == "air";
        var frame = flight ? new Basis(Vector3.Up, Mathf.Pi / 2) : Basis.Identity;
        frame *= Basis.Identity.Scaled(new(width, height, span));
        var parent = fit.Kind is Kind.Boat or Kind.Warship or Kind.Support or Kind.Sub
            ? model.GetNode<Node3D>("FloatingBody") : model;
        Attach(parent, "ServiceBays", p => ServiceBays(p, fit, flight), new(frame, at), 82 + span * 48);
    }

    private static Color UtilityFinish(int version) => version switch
    {
        1 => Alloy, 2 => Olive, 3 => Sand, 4 => Graphite, _ => Sage
    };

    private static void HelmetOptics(Parts p, int optics, int night)
    {
        // Hinged bracket above the existing visor. The daylight monocular is
        // stowed upright when the two night lenses are fitted.
        p.Box(Graphite, new(.132f,.196f,0), new(.054f,.071f,.078f));
        p.Rod(Alloy, new(.166f,.193f,-.041f), new(.166f,.193f,.041f), .011f, 8);
        if (optics > 0)
        {
            float top = .246f + optics * .008f;
            p.Rod(UtilityFinish(optics), new(.169f,.188f,0), new(.156f,top,0), .023f);
            p.Rod(Glass, new(.156f,top,0), new(.155f,top+.006f,0), .019f);
        }
        if (night == 0) return;
        p.Box(Rubber, new(.17f,.16f,0), new(.024f,.064f,.088f));
        foreach (int side in Sides)
        {
            float z = side * .033f, x = .214f + night * .007f;
            p.Rod(UtilityFinish(night), new(.149f,.133f,z), new(x,.133f,z), .028f);
            p.Rod(Rubber, new(x-.008f,.133f,z), new(x+.005f,.133f,z), .03f);
            p.Rod(new("447573"), new(x+.005f,.133f,z), new(x+.008f,.133f,z), .022f);
        }
    }

    private static void WebbingTools(Parts p, OpFit fit)
    {
        int V(string name) => fit.Utilities.GetValueOrDefault(name);
        if (V("map") is int map and > 0)
        {
            float width = .113f + .009f * map;
            p.Box(UtilityFinish(map), new(.179f,.377f,0), new(.037f,.074f,width));
            p.Box(Glass, new(.2f,.378f,0), new(.008f,.055f,width-.024f));
            if (V("memory") is int memory and > 0)
                p.Box(UtilityFinish(memory), new(.203f,.382f,width/2-.009f), new(.012f,.038f,.013f));
        }
        if (V("relay") is int relay and > 0)
        {
            p.Box(UtilityFinish(relay), new(-.152f,.45f,-.182f), new(.068f,.068f,.028f));
            p.Rod(Rubber, new(-.13f,.47f,-.188f), new(-.072f,.562f,-.142f), .006f, 6);
            p.Rod(Rubber, new(-.072f,.562f,-.142f), new(.051f,.543f,-.135f), .006f, 6);
        }
        if (V("power") is int power and > 0)
        {
            p.Box(UtilityFinish(power), new(-.182f,.445f,.161f), new(.104f,.094f,.048f));
            if (V("cell") is int cell and > 0)
                p.Rod(UtilityFinish(cell), new(-.221f,.463f,.19f), new(-.148f,.463f,.19f), .017f, 8);
        }
        if (V("medical") is int medical and > 0)
        {
            p.Box(UtilityFinish(medical), new(-.193f,.295f,.195f), new(.102f,.129f,.047f));
            p.Box(Ivory, new(-.193f,.322f,.22f), new(.096f,.019f,.009f));
            p.Box(Amber, new(-.225f,.293f,.222f), new(.012f,.052f,.012f));
        }
        if (V("ammo") is int ammo and > 0)
            for (int i = -1; i <= 1; i++)
            {
                float z = .099f * i;
                p.Box(UtilityFinish(ammo), new(.201f,.258f,z), new(.026f,.115f,.063f));
                p.Box(Rubber, new(.206f,.283f,z), new(.027f,.015f,.067f));
            }
    }

    // Order from port to starboard. Nested modules are drawn on their housing.
    private static readonly string[] ServiceModules =
    [
        "radio", "fire", "medical", "repair", "pack", "ammo", "shell", "bay",
        "rescue", "recovery", "power", "map", "optics", "night", "sonar", "radar"
    ];

    private static void ServiceBays(Parts p, OpFit fit, bool flight)
    {
        int V(string name) => fit.Utilities.GetValueOrDefault(name);
        var modules = ServiceModules.Where(fit.Utilities.ContainsKey).ToArray();
        float pitch = Math.Min(.34f, 1.96f / modules.Length);
        p.Box(Graphite, new(0,-.064f,0), new(.458f,.194f,pitch * modules.Length));
        for (int i = 0; i < modules.Length; ++i)
        {
            string family = modules[i];
            int v = V(family);
            float z = (i - (modules.Length - 1) * .5f) * pitch;
            float h = flight ? .078f : v switch { 1 => .12f, 3 => .216f, 4 => .194f, _ => .16f };
            Color paint = UtilityFinish(v);
            if (flight) paint = paint.Lerp(Alloy, .58f);
            p.Box(paint, new(0,h/2+.03f,z), new(.412f,h,pitch*.937f));
            h += .03f;
            // All details are local to the top of their own hatch, including
            // on narrow, fully loaded racks. No gear is inferred from the hull.
            Vector3 At(float x, float y, float dz = 0) => new(x,h+y,z+pitch*dz);
            void Plate(Color c, float x, float length, float depth, float y = .014f) =>
                p.Box(c, At(x,y), new(length,.031f,pitch*depth));
            void Child(string key, float x)
            {
                int child = V(key);
                if (child > 0) p.Box(UtilityFinish(child), At(x,.024f), new(.068f,.05f,pitch*.46f));
            }
            switch (family)
            {
                case "radio":
                    Plate(Rubber, -.057f, .194f, .73f);
                    Child("relay", .105f);
                    if (flight || fit.Kind == Kind.Sub)
                        p.Box(paint, At(-.054f,.19f), new(.039f,.391f,pitch*.45f), new Basis(Vector3.Right,.34f));
                    else
                    {
                        p.Rod(Alloy, At(-.057f,0), At(-.057f,.112f), .033f, 8);
                        p.Rod(Graphite, At(-.057f,.111f), At(-.153f,.764f+.134f*v), .01f, 6);
                    }
                    break;
                case "radar":
                case "sonar":
                    bool dish = family == "radar";
                    float rise = dish && !flight ? .293f + .051f*v : .063f;
                    float radius = Math.Min(.177f, pitch*.46f);
                    p.Rod(Graphite, At(0,0), At(0,rise), radius*.52f);
                    p.Rod(dish ? Ivory : Rubber, At(0,rise), At(0,rise+.108f), radius, 16);
                    p.Rod(paint, At(0,rise+.108f), At(0,rise+.14f), radius*.82f, 16);
                    break;
                case "optics":
                case "night":
                    float lens = Math.Min(.078f, pitch*.40f);
                    p.Rod(Rubber, At(-.094f,lens), At(.116f,lens), lens);
                    p.Rod(family == "night" ? new("456a61") : Glass,
                        At(.115f,lens), At(.127f,lens), lens*.73f);
                    break;
                case "map":
                    Plate(Glass, -.036f, .241f, .73f);
                    Child("memory", .135f);
                    break;
                case "power":
                    for (int j=0; j<4; ++j) Plate(Graphite, -.15f+j*.059f, .031f, .82f);
                    Child("cell", .128f);
                    break;
                case "fire":
                case "recovery":
                    float drum = Math.Min(.092f, pitch*.36f);
                    p.Rod(family == "fire" ? Red : Alloy, At(-.184f,drum), At(.092f,drum), drum);
                    p.Rod(Graphite, At(-.066f,drum), At(-.036f,drum), drum*1.06f);
                    if (family == "recovery") Child("link", .146f);
                    else p.Rod(Alloy, At(.092f,drum), At(.149f,drum), drum*.4f);
                    break;
                case "rescue":
                    Plate(Amber, 0, .16f, .92f);
                    if (V("stretcher") is int stretcher and > 0)
                        foreach (int s in Sides)
                            p.Rod(UtilityFinish(stretcher), At(-.215f,.026f,.36f*s), At(.215f,.026f,.36f*s), .023f);
                    break;
                default:
                    foreach (int s in Sides) Plate(Graphite, .131f*s, .026f, .94f);
                    Plate(family switch
                    {
                        "medical" => Ivory, "repair" => Amber, "ammo" => Sand,
                        "shell" => Alloy, "bay" => Rubber, _ => Sage
                    }, 0, .132f, .35f);
                    if (family == "bay") Child("seat", 0);
                    if (family == "pack") Child("pouch", 0);
                    break;
            }
        }
    }
}
