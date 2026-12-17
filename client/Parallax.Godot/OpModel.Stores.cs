using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

internal static partial class VehicleModels
{
    // Loaded items have their own mount identity. Empty rails and clips remain on
    // the model, including when a replay is rewound after a single launch.
    internal readonly record struct OpStore(Node3D Node, string Id, int Rank, bool Missile)
    {
        public void Pose(ReadOnlySpan<ComponentState> components, int ammo)
        {
            foreach (ref readonly var c in components)
                if (c.MountId == Id)
                {
                    Node.Visible = c.Total == 0 || c.Remaining >= Rank;
                    return;
                }
            // Legacy views have only the aggregate ammunition readout.
            Node.Visible = components.IsEmpty && (!Missile || ammo > 0);
        }
    }

    internal static OpStore[] AttachStores(Node3D model, OpFit fit, Color team, Archipelago stage, string layer)
    {
        if (fit.Racks.Count + fit.Belt.Count == 0) return [];
        var cache = FitLibraries.GetOrCreateValue(stage.Grain);
        List<OpStore> stores = [];
        var socket = fit.Kind switch
        {
            Kind.Infantry => model.GetNode<Node3D>("Body"),
            Kind.Warship or Kind.Boat or Kind.Support or Kind.Sub => model.GetNode<Node3D>("FloatingBody"),
            _ => model
        };
        void Item(Mount mount, int rank, PropShape shape, Vector3 at, Basis basis)
        {
            if (!cache.Props.TryGetValue(shape, out var mesh)) cache.Props[shape] = mesh = OperationProp(shape);
            var item = new MeshInstance3D
            {
                Name = $"Store{stores.Count}", Mesh = mesh, MaterialOverride = cache.PropFinish,
                Transform = new(basis, at)
            };
            if (shape == PropShape.Missile)
            {
                var type = Catalog.Get(mount.Part).Family;
                int seeker = mount.Children.Length > 0 ? mount.Children[0].Part[^1] - '0' : 0;
                var trim = OpKit(fit, stage, team, layer, $"Band{type}{seeker}", p =>
                {
                    var tint = type switch
                    {
                        "aam" => Ivory, "agm" => Olive, "ssm" => Sage, "sam" => Amber, _ => Graphite
                    };
                    p.Rod(tint,new(.098f,0,0),new(.264f,0,0),.1f,16);
                    if (seeker > 0)
                    {
                        p.Rod(Graphite,new(1.104f,0,0),new(1.13f,0,0),.078f,16);
                        p.Rod(Glass,new(1.232f,0,0),new(1.28f+.009f*seeker,0,0),.046f,16);
                    }
                });
                item.AddChild(trim);
            }
            socket.AddChild(item);
            stores.Add(new(item, mount.Id, rank, shape == PropShape.Missile));
        }
        if (fit.Kind == Kind.Infantry)
        {
            int clips = 0, mines = 0;
            foreach (var m in fit.Belt)
            {
                PropShape shape = OpObjectVisual.Shape(Catalog.Get(m.Part).Family);
                bool mine = shape == PropShape.Mine;
                // Bulk stores are inside the pack. Show only the outer clips.
                for (int rank = 1; rank <= m.Count && (mine ? mines < 2 : clips < 4); rank++)
                {
                    if (mine)
                        Item(m, rank, shape, new((fit.Has("pack") ? -.559f : -.22f) - .09f*mines++, .269f, 0),
                            new Basis(Vector3.Back, Mathf.Pi/2));
                    else
                        Item(m, rank, shape, new(.165f, .117f, (clips++ - 1.5f)*.11f), Basis.Identity);
                }
            }
            return [.. stores];
        }
        if (fit.Racks.Count == 0) return [];

        // +X is the nose. Ports carry up to three visible stores. Large stacks
        // remain represented by the closed magazine in the loadout.
        int limit = Math.Min(4, fit.Racks.Count);
        bool wing = fit.Kind is Kind.Jet or Kind.Twin or Kind.Delta or Kind.Sweep;
        Vector3 Anchor(int index)
        {
            int side = (index & 1)*2 - 1;
            int row = index / 2;
            return fit.Kind switch
            {
                Kind.Warship or Kind.Support => new(-8.86f-3.2f*row, 3.835f, 1.212f*side),
                Kind.Boat => new(-1.21f + 2.92f*row, 1.46f, 1.013f*side),
                Kind.Sub => new(-2.41f + 3.10f*row, .81f, .948f*side),
                Kind.Helicopter or Kind.Cargo or Kind.Tilt => new(-.69f - row*2.95f, -.38f, side*(fit.Kind == Kind.Cargo ? 2.31f : 1.78f)),
                Kind.Jet or Kind.Twin or Kind.Delta or Kind.Sweep =>
                    new(fit.Kind == Kind.Sweep ? -1.99f : -1.13f, -.461f, side*(2f+row*1.19f)),
                Kind.Truck or Kind.Transport or Kind.Recovery => new(-1.58f, 2.65f + row*.51f, side*.72f),
                _ => new(-1.66f, 2.15f + row*.51f, side*1.56f)
            };
        }
        var pylons = OpKit(fit,stage,team,layer,"Rails",p =>
        {
            for (int i=0; i<limit; i++)
            {
                var a = Anchor(i);
                var rack = fit.Racks[i];
                float width = .131f + .494f * Mathf.Clamp(rack.Children.Length-1,0,2);
                float length = .74f + .108f * (rack.Part[^1] - '0');
                if (wing)
                    p.Panel(Graphite,a.Z,.101f,[new(a.X-.514f,.121f),new(a.X+.661f,.121f),
                        new(a.X+.412f,-.362f),new(a.X-.442f,-.362f)]);
                else if (fit.Kind is Kind.Warship or Kind.Support)
                    Container(p,a-Vector3.Up*.837f,new(2.66f,1.217f,1.69f),new("697476"));
                else if (fit.Kind is Kind.Helicopter or Kind.Cargo or Kind.Tilt)
                    p.Box(Graphite,new(a.X,a.Y+.153f,a.Z*.57f),new(.64f,.14f,Math.Abs(a.Z)));
                else
                    p.Box(Olive,a-Vector3.Up*.45f,new(length,.61f,.21f));
                var rail = a + Vector3.Up * (layer == "air" ? .129f : -.129f);
                p.Box(Graphite,rail,new(length,.075f,width));
                p.Box(team,rail + Vector3.Right*(length*.35f),new(.064f,.08f,width+.01f));
            }
        });
        socket.AddChild(pylons);
        for (int i=0; i<limit; i++)
        {
            var children = fit.Racks[i].Children;
            int n = Math.Min(3, children.Length);
            for (int j=0; j<n; j++)
            {
                var child = children[j];
                var a = Anchor(i) + Vector3.Back * ((j - .5f*(n-1)) * .494f);
                float length = .87f + .055f*(child.Part[^1]-'0');
                Item(child, 1, PropShape.Missile, a, Basis.Identity.Scaled(new(length,1,1)));
            }
        }
        return [.. stores];
    }
}
