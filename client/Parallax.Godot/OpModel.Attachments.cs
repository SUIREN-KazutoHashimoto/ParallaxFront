using Godot;
using Parallax.Core.Operations;
using System.Runtime.CompilerServices;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    // Only fitted, visible items are passed in. Equivalent fits share geometry, independent
    // of roster number, slot id and checkpoint. Node visibility belongs to the actor.
    internal sealed class OpFit
    {
        private readonly Dictionary<string, int> variants = [];
        public readonly Kind Kind;
        public readonly string Key;
        public readonly List<Mount> Racks = [];
        public readonly List<Mount> Hands = [], Belt = [];
        public readonly Dictionary<string, int> Utilities = [];

        public OpFit(Entry entry)
        {
            Kind = entry.Kind;
            var signature = new System.Text.StringBuilder();
            void Read(Mount[] items, bool payload = false)
            {
                foreach (var mount in items)
                {
                    string family = Catalog.Get(mount.Part).Family;
                    variants.TryAdd(family, mount.Part[^1] - '0');
                    if (!payload) Utilities.TryAdd(family, mount.Part[^1] - '0');
                    if (family == "rack") Racks.Add(mount);
                    if (family is "grenade" or "smoke" or "flare" or "mine") Belt.Add(mount);
                    if (family is "pistol" or "rifle" or "smg" or "precision" or "light" or "heavy" or "rocket" or "launcher")
                        Hands.Add(mount);
                    signature.Append('(').Append(mount.Part).Append('*').Append(mount.Count);
                    Read(mount.Children, payload || family is "aam" or "agm" or "sam" or "ssm" or "asm");
                    signature.Append(')');
                }
            }
            Read(entry.Gear);
            Key = signature.ToString();
        }

        public int Type(string family) => variants.GetValueOrDefault(family);
        public bool Has(string family) => variants.ContainsKey(family);
    }

    private sealed class FitCache
    {
        public readonly Dictionary<string, ShaderMaterial> Finishes = [];
        public readonly Dictionary<Color, Mesh> TrackShell = [];
        public readonly Dictionary<(Kind, Color, string, string), Mesh?> Meshes = [];
        public readonly Dictionary<PropShape, Mesh> Props = [];
        public readonly StandardMaterial3D PropFinish = new() { VertexColorUseAsAlbedo = true, Roughness = .67f };
        public readonly StandardMaterial3D Scorch = new()
        {
            VertexColorUseAsAlbedo = true, AlbedoColor = new("6e6860"), Metallic = .08f, Roughness = .94f
        };
    }
    private static readonly ConditionalWeakTable<Texture2D, FitCache> FitLibraries = new();

    internal static Material OpScorch(Archipelago stage) => FitLibraries.GetOrCreateValue(stage.Grain).Scorch;

    private static Node3D OpKit(OpFit fit, Archipelago stage, Color team, string layer, string name, Action<Parts> draw)
    {
        var cache = FitLibraries.GetOrCreateValue(stage.Grain);
        var key = (fit.Kind, team, fit.Key, name);
        if (!cache.Meshes.TryGetValue(key, out var mesh))
        {
            var body = new Parts();
            draw(body);
            mesh = body.Mesh();
            if (cache.Meshes.Count >= 96) cache.Meshes.Remove(cache.Meshes.Keys.First());
            cache.Meshes.Add(key, mesh);
        }
        if (!cache.Finishes.TryGetValue(layer, out var material))
        {
            material = Coating(stage, layer);
            material.SetShaderParameter("exercise", true);
            cache.Finishes.Add(layer, material);
        }
        return new MeshInstance3D { Mesh = mesh, Name = name, MaterialOverride = material };
    }

    internal static Node3D OpCarry(OpFit fit, Mount mount, Color team, Archipelago stage)
    {
        var item = Catalog.Get(mount.Part).Family;
        return OpKit(fit, stage, team, "ground", "Carried" + mount.Part, p =>
        {
            int variant = mount.Part[^1] - '0';
            var finish = variant switch { 1 => Alloy, 3 => Sand, 4 => Sage, 5 => Graphite, _ => Olive };
            float size = item switch
            {
                "precision" => 1.26f, "smg" => .78f, "light" => 1.14f, "heavy" => 1.3f, _ => 1
            };
            size *= .95f + .025f * variant;
            if (item == "pistol")
            {
                p.Box(finish, new(.06f,.004f,0), new(.216f*size,.052f,.035f));
                p.Box(Graphite, new(.025f,-.027f,0), new(.163f,.018f,.032f));
                p.Box(team, new(-.019f,.032f,0), new(.022f,.011f,.024f));
            }
            else if (item == "rocket")
            {
                p.Rod(finish, new(-.34f, 0, 0), new(.54f*size, 0, 0), .073f);
                for (int n = 0; n < 5; n++)
                {
                    float x = -.27f + n * .193f;
                    p.Rod(n == 3 ? team : Graphite, new(x, 0, 0), new(x + .025f, 0, 0), .078f);
                }
            }
            else if (item == "launcher")
            {
                p.Panel(finish, 0, .068f, [new(-.275f,.015f),new(.135f,.036f),new(.126f,-.056f),new(-.275f,-.085f)]);
                p.Rod(Graphite, new(.108f,0,0), new(.42f*size,0,0), .053f);
                p.Rod(finish, new(.139f,-.082f,-.088f), new(.139f,-.082f,.088f), .098f);
                p.Rod(team, new(.358f,0,0), new(.378f,0,0), .055f);
            }
            else
            {
                p.Panel(finish, 0, .067f, [new(-.31f*size,.018f),new(.18f*size,.036f),new(.2f*size,-.037f),
                    new(-.16f*size,-.042f),new(-.27f*size,-.084f),new(-.31f*size,-.068f)]);
                p.Box(Graphite, new(.196f*size, 0, 0), new(.351f*size, .063f, .061f));
                for (int n = 0; n < 7; n++)
                    p.Box(n == 5 ? team : finish, new((.169f + .03f*n)*size,0,0), new(.018f*size,.071f,.071f));
                p.Rod(Rubber, new(.36f*size,0,0), new(.57f*size,0,0), .018f);
                if (item is "heavy" or "light")
                {
                    p.Box(finish, new(.112f,-.085f,.042f), new(.14f,item == "heavy" ? .196f : .14f,.129f));
                    foreach (int side in Sides)
                        p.Rod(Rubber,new(.395f*size,-.032f,side*.037f),new(.196f,-.068f,side*.055f),.011f);
                    if (item == "heavy") p.Rod(Graphite,new(.355f*size,0,0),new(.506f*size,0,0),.048f);
                }
                else p.Box(Graphite, new(.107f,-.085f,0), new(.061f,.123f,.046f), new Basis(Vector3.Back,.15f));
                if (item == "precision" || fit.Has("optics"))
                    p.Rod(Rubber, new(-.065f,.067f,0), new(.112f,.067f,0), .034f);
            }
            p.Box(Graphite, new(0,-.074f,0), new(.043f,.112f,.044f));
        });
    }

    internal static (Node3D? Payload, Node3D? Beacon) OpAttachment(Node3D model, OpFit fit, Color team,
        Archipelago stage, string layer)
    {
        var kind = fit.Kind;
        var parent = kind switch
        {
            Kind.Infantry => model.GetNode<Node3D>("Body"),
            Kind.Warship or Kind.Boat or Kind.Support or Kind.Sub => model.GetNode<Node3D>("FloatingBody"),
            _ => model
        };
        Node3D Add(string name, Action<Parts> draw)
        {
            var item = OpKit(fit, stage, team, layer, name, draw);
            parent.AddChild(item);
            return item;
        }
        Node3D? cargo = null, light = null;
        switch (kind)
        {
            case Kind.Infantry:
                if (fit.Has("radio") || fit.Has("vest"))
                    Add("Harness", p =>
                    {
                        if (fit.Has("radio"))
                        {
                            p.Box(Olive, new(-.156f, .428f, -.145f), new(.089f, .136f, .064f));
                            p.Rod(Graphite, new(-.157f, .479f, -.145f), new(-.205f,
                                .684f + .041f * fit.Type("radio"), -.176f), .005f, 6);
                        }
                        if (fit.Has("vest"))
                        {
                            var cloth = fit.Type("vest") is 2 or 4 ? Olive : Sand;
                            p.Box(cloth, new(.15f,.285f,0), new(.05f,.186f,.32f));
                            foreach (int s in Sides)
                                p.Box(team, new(.177f,.281f,.11f*s), new(.009f,.037f,.049f));
                        }
                    });
                break;
            case Kind.Tank or Kind.HeavyTank or Kind.LightTank:
                ClearExerciseMark(model, stage, team);
                Add("Mantle", p => TrackStyle(p, fit, team));
                break;
            case Kind.Four or Kind.Six or Kind.Eight:
                Add("Cab", p => ScoutStyle(p, fit, team));
                break;
            case Kind.Transport or Kind.Recovery or Kind.Truck:
                Add("WorkBed", p => WorkStyle(p, fit, team));
                if (fit.Has("supply") && kind == Kind.Transport)
                    cargo = Add("Freight", p => Container(p, new(-3.055f, 1.425f, 0), new(.3f, .56f, 1.49f), Sand));
                break;
            case Kind.Helicopter or Kind.Cargo:
                bool helicopter = kind == Kind.Helicopter;
                if (fit.Has("bay"))
                    Add("Steps", p =>
                    {
                        float z = helicopter ? 1.142f : 1.602f;
                        float y = helicopter ? -.769f : -1.026f;
                        float x = helicopter ? .4f : -2.348f;
                        float w = helicopter ? 1.741f : 2.1f;
                        foreach (int side in Sides)
                        {
                            p.Box(Graphite, new(x,y,side*z),new(w,.101f,.414f));
                            for (int i=0;i<11;i++)
                                p.Box(i%2==0 ? Amber : Olive,new(x+w*(i-5)/11,y,side*(z+.207f)),new(w/11,.089f,.022f));
                        }
                    });
                if (fit.Has("supply"))
                    cargo = Add("Freight", p =>
                    {
                        foreach (int side in Sides)
                        {
                            var size = helicopter ? new Vector3(.951f,.339f,.413f) : new Vector3(1.983f,.55f,.641f);
                            Vector3 position = helicopter ? new(.37f,-.548f,1.253f*side) : new(-2.315f,-.704f,1.782f*side);
                            Container(p, position, size, side > 0 ? Sand : Olive);
                        }
                    });
                break;
            case Kind.Warship:
                if (fit.Has("naval"))
                    Add("UpperDeck", p => DeckStyle(p, fit, team));
                break;
            case Kind.Support:
                Add("Hoist", p => Hoist(p, new(-7.5f, 2.44f, 0), 2.94f, team));
                if (fit.Has("supply")) cargo = Add("Freight", p =>
                {
                    foreach (int side in Sides)
                        Container(p, new(-9.99f, 3.38f, 1.028f*side), new(4.21f, 2.01f, 1.95f),
                            side > 0 ? team.Darkened(.32f) : Sand);
                });
                break;
            case Kind.Boat or Kind.Sub or Kind.Tilt:
                string shape = kind switch { Kind.Boat => "boat", Kind.Sub => "sub", _ => "vtol" };
                int load = Math.Max(fit.Type("bay"), fit.Type("sonar"));
                if (load > 0)
                {
                    var bag = CargoKit(shape, load, 0, fit.Type("supply"), fit.Type("power"));
                    // The point is already expressed in local floating-body space, so following
                    // the hull is automatic here, including when the spectator seeks.
                    parent.AddChild(bag);
                }
                break;
        }
        if (fit.Has("rescue") && kind is Kind.Truck or Kind.Transport or Kind.Recovery or Kind.Four or Kind.Six or Kind.Eight)
        {
            bool armor = kind is Kind.Four or Kind.Six or Kind.Eight;
            light = Add("PassengerFlag", p =>
            {
                float x = armor ? -.95f : -.58f;
                float y = armor ? 2.87f : 2.31f;
                p.Rod(Graphite, new(x,y-.49f,.56f), new(x,y+.41f,.56f), .024f);
                p.Box(Sunflower, new(x-.246f,y+.202f,.56f), new(.485f,.396f,.029f));
                p.Box(team, new(x-.422f,y+.202f,.56f), new(.068f,.399f,.032f));
            });
        }
        return (cargo, light);
    }

    // The P5 artwork bakes a capped exercise marker onto the central hull. Omit those
    // isolated faces in the P7 shell so removing the corresponding mount is visible.
    private static void ClearExerciseMark(Node3D model, Archipelago stage, Color team)
    {
        var hull = model.GetNode<MeshInstance3D>("Body");
        var cache = FitLibraries.GetOrCreateValue(stage.Grain).TrackShell;
        if (!cache.TryGetValue(team, out var replacement))
        {
            using var arrays = hull.Mesh.SurfaceGetArrays(0);
            var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            static bool Marker(Vector3 v) => v.X > 1.1f && v.Y is > 1.8f and < 2.3f && Mathf.Abs(v.Z) < .17f;
            var indices = new List<int>(vertices.Length);
            for (int i = 0; i < vertices.Length; i += 3)
            {
                if (Marker(vertices[i]) && Marker(vertices[i+1]) && Marker(vertices[i+2])) continue;
                indices.Add(i);
                indices.Add(i + 1);
                indices.Add(i + 2);
            }
            arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            cache.Add(team, replacement = mesh);
        }
        hull.Mesh = replacement;
    }

    private static void TrackStyle(Parts p, OpFit fit, Color team)
    {
        // The light chassis carries curved luggage racks. The heavy family uses a stepped
        // skirt and an overhanging rear storage basket. Each is visible against the skyline.
        bool heavy = fit.Kind == Kind.HeavyTank;
        bool light = fit.Kind == Kind.LightTank;
        if (fit.Has("main"))
        {
            float length = (heavy ? 5.81f : light ? 4.38f : 4.93f) + .084f * fit.Type("main");
            float r = heavy ? .136f : light ? .083f : .106f;
            p.Rod(Olive, new(1.18f,1.995f,0), new(length,2.114f,0), r, 12);
            p.Rod(Sage, new(1.219f,1.99f,0), new(2.435f,2.033f,0), r*1.52f, 12);
            p.Rod(Graphite, new(length-.278f,2.106f,0), new(length+.07f,2.118f,0), r*1.15f, 12);
            p.Rod(team, new(length-.368f,2.108f,0), new(length-.278f,2.111f,0), r*1.18f, 12);
        }
        foreach (int side in Sides)
        {
            float z = side * 1.37f;
            if (heavy)
            {
                p.Panel(Sage, side * .89f, 1.24f, [new(-1.127f,2.036f),new(1.842f,1.914f),
                    new(2.13f,2.012f),new(.486f,2.551f),new(-1.127f,2.602f)]);
                for (int i=0; i<6; ++i)
                {
                    float x = i*.547f - 1.491f;
                    p.Panel(i==2 ? team : i%2==0 ? Olive : Sage, side*1.542f,.164f,
                        [new(x,1.759f),new(x+.49f,1.849f),new(x+.479f,2.307f),new(x,2.414f)]);
                    p.Box(Graphite, new(x+.244f,2.273f,side*1.649f), new(.264f,.036f,.051f));
                }
                p.Rod(Olive,new(-2.864f,2.459f,z*.63f),new(-2.954f,3.26f,z*.71f),.044f);
            }
            if (light)
            {
                p.Rod(Olive,new(-1.22f,2.445f,z*.52f),new(-1.381f,3.131f,z*.54f),.045f);
                p.Rod(Graphite,new(-1.391f,3.131f,z*.54f),new(-.524f,3.131f,z*.54f),.027f);
            }
            if (light)
            {
                p.Rod(Olive, new(-2.93f,1.84f,z), new(-2.34f,1.84f,z), .27f, 16);
                p.Rod(Sand, new(-2.72f,1.84f,z), new(-2.66f,1.84f,z), .28f, 16);
                p.Rod(Olive, new(-2.33f,1.84f,z), new(-1.94f,2.02f,z), .055f);
            }
            if (heavy || fit.Has("armor"))
            {
                int patches = heavy ? 8 : 4;
                float depth = .084f + fit.Type("armor") * .017f;
                for (int i = 0; i < patches; i++)
                {
                    float x = (i - (patches - 1)*.5f) * .734f;
                    p.Panel(i == 1 ? team : (i%2 == 0 ? Sage : Olive), side * 1.771f, depth,
                        [new(x-.348f,1.31f),new(x+.34f,1.31f),new(x+.33f,.852f),new(x-.29f,heavy?.64f:.82f)]);
                    p.Box(Graphite, new(x, 1.222f, side*(1.78f + depth/2)), new(.574f,.023f,.03f));
                }
            }
            if (heavy) p.Rod(Graphite, new(-2.89f,1.63f,side*.86f), new(-2.89f,2.4f,side*.86f), .047f);
        }
        if (heavy) Container(p, new(-2.631f,2.208f,0), new(.792f,.675f,2.459f), Olive);
        if (light)
        {
            p.Box(Olive,new(-.922f,3.132f,0),new(1.152f,.076f,1.67f));
            p.Box(team,new(-.632f,3.172f,0),new(.163f,.035f,1.64f));
        }
        if (fit.Has("vehicle"))
        {
            p.Rod(Graphite, new(.024f,2.525f,.501f), new(.024f,2.866f,.501f), .159f);
            p.Box(Sage, new(.066f,2.861f,.501f), new(.465f,.296f,.441f));
            p.Box(Glass, new(.299f,2.864f,.501f), new(.034f,.107f,.288f));
        }
        p.Box(team, new(-.54f,2.469f,0), new(.351f,.054f,.304f));
    }

    private static void ScoutStyle(Parts p, OpFit fit, Color team)
    {
        int n = fit.Kind == Kind.Four ? 2 : fit.Kind == Kind.Six ? 3 : 4;
        foreach (int side in Sides)
        {
            // Bridge the unused wheel openings of the shorter variants.
            if (n < 4)
            {
                float half = n == 2 ? 1.42f : .41f;
                for (int i = 0; i < (n == 2 ? 1 : 2); i++)
                {
                    float x = n == 2 ? 0 : (i == 0 ? -1.195f : 1.195f);
                    Container(p, new(x,.867f,side*1.23f), new(half*2,.898f,.514f), Olive);
                }
            }
            if (fit.Has("armor"))
            {
                p.Box(Olive, new(-.289f,1.423f,side*1.47f), new(4.739f,.16f,.086f));
                for (int j=0; j<7; j++) p.Box(j==2 ? team : Sage,
                    new(j*.636f-2.195f,1.447f,side*1.523f), new(.573f,.162f,.042f));
            }
        }
        p.Rod(Graphite, new(-.183f,2.354f,0), new(-.183f,2.439f,0), .517f, 16);
        if (fit.Has("cannon"))
        {
            p.Panel(Olive,0,.914f,[new(-.764f,2.399f),new(.41f,2.399f),new(.37f,2.641f),
                new(.098f,2.846f),new(-.527f,2.846f)]);
            p.Rod(Graphite, new(.1f,2.65f,0), new(1.476f+.12f*fit.Type("cannon"),2.685f,0), .061f);
            p.Box(team, new(-.313f,2.632f,0), new(.164f,.274f,.942f));
        }
    }

    private static void Container(Parts p, Vector3 c, Vector3 size, Color tint)
    {
        p.Box(tint, c, size);
        var dark = tint.Darkened(.29f);
        foreach (int s in Sides)
        {
            for (int n = 0; n <= 8; n++)
            {
                float u = (n - 4f) / 8;
                Vector3 rib = new(size.X*.028f,size.Y*1.04f,size.Z*.046f);
                p.Box(n is 0 or 8 ? Graphite : dark, c + new Vector3(size.X*u,0,size.Z*.498f*s), rib);
            }
            p.Box(Graphite, c + new Vector3(size.X*.5f*s,0,0), new(size.X*.017f,size.Y*.84f,size.Z*.055f));
            p.Box(dark, c + new Vector3(0,size.Y*.5f,s*size.Z*.42f), new(size.X, size.Y*.069f, size.Z*.04f));
        }
    }

    private static void Hoist(Parts p, Vector3 foot, float scale, Color team)
    {
        Vector3 At(float x,float y,float z) => foot + new Vector3(x,y,z)*scale;
        p.Rod(Olive,foot,At(0,.49f,0),.319f*scale);
        p.Rod(Sunflower,At(0,.48f,0),At(0,1.51f,0),.205f*scale);
        p.Rod(Graphite, At(0,.67f,.153f), At(-1.27f,1.291f,.153f),.068f*scale);
        p.Rod(Sunflower, At(.196f,1.448f,0), At(-1.513f,1.432f,0),.148f*scale,6);
        p.Rod(team, At(-1.501f,1.432f,0), At(-1.676f,1.428f,0),.123f*scale);
        p.Rod(Rubber, At(-1.593f,1.45f,0), At(-1.593f,.99f,0),.012f*scale,6);
        p.Rod(Graphite, At(-1.593f,.99f,0), At(-1.593f,.888f,0),.054f*scale);
    }

    private static void WorkStyle(Parts p, OpFit fit, Color team)
    {
        p.Box(Graphite,new(-.47f,1.983f,0),new(.419f,.092f,1.5f));
        p.Box(team,new(-.47f,2.038f,0),new(.376f,.041f,1.432f));
        foreach (int s in Sides)
            p.Box(Amber,new(-.47f,2.079f,s*.594f),new(.287f,.067f,.242f));
        if (fit.Kind == Kind.Truck) return;
        p.Box(Graphite,new(-2.496f,.897f,0),new(1.282f,.311f,1.696f));
        p.Box(Sage,new(-2.508f,1.126f,0),new(1.362f,.183f,2.02f));
        foreach (int s in Sides)
        {
            p.Box(Red,new(-3.206f,1.112f,s*.809f),new(.064f,.162f,.284f));
            p.Box(Rubber,new(-3.013f,.773f,s*.807f),new(.062f,.623f,.418f));
        }
        if (fit.Kind == Kind.Recovery)
        {
            if (fit.Has("recovery")) Hoist(p, new(-1.687f,1.274f,0), 1.073f, team);
            Container(p, new(-2.531f,1.449f,0),new(.792f,.446f,1.862f),Olive);
        }
        else
        {
            Vector3[] Ring(float x, float height) => [new(x,1.144f,-.973f),new(x,1.945f,-.973f),
                new(x,height,-.806f),new(x,height,.806f),new(x,1.945f,.973f),new(x,1.144f,.973f)];
            var canvas = new Color("747156");
            p.Loft(Enumerable.Range(0,11).Select(i=>Ring(-3.046f+i*.212f,i%2==0?2.268f:2.224f)).ToArray(),
                (j,k)=>k==2 ? Sage : j%2==0 ? canvas : canvas.Darkened(.087f),false);
            for (int i=0; i<6; i++)
            {
                float x = -3.046f+i*.424f;
                p.Box(i==2 ? team : Olive,new(x,1.713f,0),new(.041f,1.132f,1.969f));
            }
            foreach(int side in Sides)
                p.Box(Graphite,new(-1.996f,1.313f,side*.99f),new(2.17f,.102f,.036f));
        }
    }

    private static void DeckStyle(Parts p, OpFit fit, Color team)
    {
        if (fit.Has("naval"))
        {
            p.Rod(Graphite,new(9.714f,2.691f,0),new(9.714f,3.156f,0),1.159f,24);
            p.Panel(Alloy,0,1.941f,[new(8.596f,3.109f),new(10.77f,3.109f),new(10.315f,4.061f),new(8.768f,4.061f)]);
            p.Rod(Graphite,new(9.99f,3.657f,0),new(13.26f,3.993f,0),.095f,12);
            p.Box(team,new(9.234f,3.522f,0),new(.211f,.731f,1.991f));
        }
    }
}
