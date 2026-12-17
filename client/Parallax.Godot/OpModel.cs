using System.Collections.Immutable;
using Godot;
using Parallax.Core.Fields;
using Parallax.Core.Operations;

namespace Parallax.Client;

/// <summary>One detailed, spectator-only rig. The caller supplies the actor transform and projected state.
/// The model never polls the simulation or a clock, even for the wheels, crew and water effects.</summary>
internal sealed class OpModel
{
    // The older artwork expects local grain and a level stage for the foot solver. These are
    // shared among all live rigs. Terrain slope is already applied to Root by the population.
    private static WeakReference<Archipelago>? previous;
    private readonly Archipelago finish;
    private readonly Body body;
    private readonly Node3D model;
    private readonly Node3D? pack, payload, beacon, turret, exhaust;
    private readonly VehicleModels.OpStore[] stores;
    private readonly WalkerPose? walker;
    private readonly ShaderMaterial? effect;
    private readonly MultiMesh? wheels;
    private readonly float length;
    private readonly float phase;
    private readonly bool preview;
    private readonly List<(GeometryInstance3D Node, Material? Finish)> skins = [];
    private bool damaged;
    public Node3D Root { get; } = new() { Name = "Detailed" };

    private static Archipelago PaintStage()
    {
        if (previous != null && previous.TryGetTarget(out var stage)) return stage;
        const int n = 12;
        var flags = Enumerable.Repeat(true, n * n).ToImmutableArray();
        var grid = new FieldMap(n, n, 0, [.. Enumerable.Repeat(0, n * n)], flags);
        stage = new(new FieldTerrain(grid, new(14, "clear"), 0, flags, true));
        previous = new(stage);
        return stage;
    }

    public OpModel(Entry entry, bool preview = false)
    {
        this.preview = preview;
        finish = PaintStage();
        var kind = entry.Kind;
        body = Catalog.Bodies[(int)kind];
        var team = new Color(entry.Team == 0 ? "43c9c9" : "e46949");
        phase = Mathf.PosMod(entry.X * .357f + entry.Z * .163f, 1);
        string layer = body.Domain switch
        {
            Domain.Air => "air", Domain.Sea => "surface", Domain.Sub => "underwater", _ => "ground"
        };
        string shape = kind switch
        {
            Kind.Infantry => "infantry", Kind.LightTank or Kind.Tank or Kind.HeavyTank => "tank",
            Kind.Four or Kind.Six or Kind.Eight => "carrier", Kind.Helicopter or Kind.Cargo => "rotor",
            Kind.Jet or Kind.Delta or Kind.Sweep => "foil", Kind.Twin => "jet", Kind.Tilt => "vtol",
            Kind.Warship or Kind.Support => "ship", Kind.Boat => "boat", Kind.Sub => "sub", _ => "truck"
        };
        model = shape switch
        {
            "rotor" => VehicleModels.OperationAircraft(kind == Kind.Helicopter, team, finish),
            "foil" => VehicleModels.OpFoil(kind, team, finish),
            _ => VehicleModels.Create(shape, layer, "", team, finish, out effect)
        };
        Root.AddChild(model);
        model.Scale = kind switch
        {
            Kind.LightTank => new(.83f, .84f, .86f), Kind.HeavyTank => new(1.11f, 1.13f, 1.08f),
            Kind.Four => new(.71f, .84f, .81f), Kind.Six => new(.845f, .93f, .92f),
            Kind.Transport or Kind.Recovery => new(1.22f, 1.22f, 1.22f),
            Kind.Support => new(1.24f, 1.08f, 1.2f), _ => Vector3.One
        };
        length = model.Scale.X;
        if (kind is Kind.Four or Kind.Six or Kind.Eight or Kind.Transport or Kind.Recovery)
        {
            wheels = model.GetChild<MultiMeshInstance3D>(0).Multimesh;
            wheels.InstanceCount = kind switch { Kind.Four => 4, Kind.Eight => 8, _ => 6 };
        }
        var fit = new VehicleModels.OpFit(entry);
        if (kind == Kind.Infantry)
        {
            if (fit.Type("pack") is int p and > 0)
            {
                pack = VehicleModels.CargoKit("infantry", p, fit.Type("pouch"), fit.Type("medical"),
                    fit.Type("vest"));
                model.AddChild(pack);
            }
            var hands = new List<Hand>();
            foreach (var mount in fit.Hands)
            {
                var carried = VehicleModels.OpCarry(fit, mount, team, finish);
                model.AddChild(carried);
                hands.Add(new(carried, mount.Id, Catalog.Get(mount.Part).Family));
            }
            walker = new(model, [.. hands]);
        }
        (payload, beacon) = VehicleModels.OpAttachment(model, fit, team, finish, layer);
        turret = VehicleModels.MountTurret(model, fit, team, finish);
        VehicleModels.UtilityFit(model, fit, team, finish, layer);
        stores = VehicleModels.AttachStores(model, fit, team, finish, layer);
        exhaust = VehicleModels.AddJetGlow(model, kind);
        Remember(model);
        Pose(new Unit { Hp = 100, Ammo = 1, Reserve = 1 }, 0);
    }

    private void Remember(Node node)
    {
        if (node.Name == "Contact" || node.Name == "Waterline" || node.Name == "WheelDust")
        {
            if (preview) ((Node3D)node).Visible = false;
            return;
        }
        if (node is GeometryInstance3D part) skins.Add((part, part.MaterialOverride));
        foreach (var child in node.GetChildren()) Remember(child);
    }

    public void Pose(Unit state, float time, ComponentState[]? components = null,
        ObjectEvent? action = null, ServiceState service = default)
    {
        var m = state.Pose;
        bool wreck = state.Mode is Activity.Disabled or Activity.Lost;
        if (wreck != damaged)
        {
            damaged = wreck;
            foreach (var (node, material) in skins)
                node.MaterialOverride = damaged ? VehicleModels.OpScorch(finish) : material;
        }
        float limit = service == default ? body.Speed : Movement.TopSpeed(body.Kind, service.Scout);
        float drive = wreck ? 0 : Mathf.Clamp(m.Speed / limit, 0, 1);
        float steering = Mathf.Clamp(m.Bank * 13f, -1, 1);
        float distance = m.Distance / length;
        float clock = wreck || service.Duty is Duty.Standby or Duty.Servicing ? 0 : time + phase;
        foreach (var store in stores) store.Pose(components, state.Ammo);
        if (payload != null) payload.Visible = preview || state.Reserve > 0;
        if (turret != null)
        {
            var gun = state;
            // A common LastShot includes the ship's missiles and secondary weapons.
            // Animate the barrel only for the corresponding projected gun event.
            if (action is { Family: not ("main" or "cannon" or "naval") }) gun.LastShot = 0;
            VehicleModels.PoseTurret(turret, gun, time, phase);
        }
        VehicleModels.PoseJetGlow(exhaust, drive, clock, wreck);
        if (beacon != null) beacon.Visible = !wreck && (state.Passengers > 0 || state.Mode is Activity.Rescue or Activity.Supply);
        switch (body.Kind)
        {
            case Kind.Infantry:
                walker!.Pose(state, drive, time, phase, action, components);
                if (pack != null) VehicleModels.PoseCargoKit(pack);
                break;
            case Kind.LightTank or Kind.Tank or Kind.HeavyTank:
                VehicleModels.RollArmor(model, true, distance, steering,
                    Stroke(VehicleModels.TankHalfWheelbase, VehicleModels.TankHalfTrack));
                Dust(clock, steering, drive);
                break;
            case Kind.Four or Kind.Six or Kind.Eight:
                Axles(distance, steering, true);
                Dust(clock, steering, drive);
                break;
            case Kind.Truck:
                VehicleModels.Suspension(model, Stroke(VehicleModels.HalfWheelbase, VehicleModels.HalfTrack),
                    distance / .427f, steering * .34f);
                break;
            case Kind.Transport or Kind.Recovery: Axles(distance, steering, false); break;
            case Kind.Twin: VehicleModels.FlyJet(model, m.Bank, m.Pitch, drive, clock); break;
            case Kind.Tilt: VehicleModels.Animate(model, true, distance, clock); break;
            case Kind.Helicopter or Kind.Cargo:
                VehicleModels.PoseAircraft(model, body.Kind == Kind.Helicopter, clock, drive);
                break;
            case Kind.Warship or Kind.Support:
                VehicleModels.SailShip(model, steering * .35f, drive, clock);
                Wake(clock, steering, drive);
                break;
            case Kind.Boat or Kind.Sub:
                VehicleModels.AnimateMarine(model, body.Kind == Kind.Sub, clock, drive > .01f, drive, steering * .32f);
                if (body.Kind == Kind.Boat) Wake(clock, steering, drive);
                break;
        }
    }

    // Sample the same displayed relief as the hull, then solve only the
    // residual wheel travel. Never sample the level workbench under a preview.
    private float Spring(float x, float z)
    {
        if (preview || damaged || !Root.IsInsideTree()) return 0;
        var point = Root.Transform * (model.Transform * new Vector3(x, 0, z));
        return Mathf.Clamp((OpLandscape.Height(point.X, point.Z) - point.Y) / model.Scale.Y, -.123f, .123f);
    }

    private Vector4 Stroke(float x, float z) =>
        new(Spring(-x,-z), Spring(x,-z), Spring(-x,z), Spring(x,z));

    private void Axles(float distance, float steering, bool armored)
    {
        int axles = wheels!.InstanceCount / 2;
        float radius = armored ? .519f : .427f;
        var spin = new Basis(Vector3.Back, -distance / radius);
        int i = 0;
        for (int side = -1; side <= 1; side += 2)
        {
            var roll = side > 0 ? spin : spin * new Basis(Vector3.Up, Mathf.Pi);
            for (int axle = 0; axle < axles; axle++)
            {
                float x = armored ? Mathf.Lerp(-2.25f, 2.25f, (float)axle / (axles - 1))
                    : axle switch { 0 => -2.46f, 1 => -1.41f, _ => 1.41f };
                float steer = axle == axles - 1 ? .39f : axles == 4 && axle == 2 ? .165f : 0;
                var rotate = new Basis(Vector3.Up, steering * steer) * roll;
                float z = side * (armored ? VehicleModels.CarrierHalfTrack : VehicleModels.HalfTrack);
                wheels.SetInstanceTransform(i++, new(rotate, new(x, radius + Spring(x,z), z)));
            }
        }
    }

    private void Dust(float clock, float turn, float drive)
    {
        if (preview || effect == null) return;
        effect.SetShaderParameter("clock", clock);
        effect.SetShaderParameter("bend", turn);
        effect.SetShaderParameter("activity", drive);
    }

    private void Wake(float clock, float turn, float drive)
    {
        if (preview || effect == null) return;
        effect.SetShaderParameter("simulation_time", clock);
        effect.SetShaderParameter("bend", turn);
        effect.SetShaderParameter("drive", drive);
    }

    private readonly record struct Hand(Node3D Prop, string Id, string Family);

    // Start with the existing stride. The projected release and firing events then
    // drive the torso, both arms and any change of grip on the carried equipment.
    private sealed class WalkerPose(Node3D model, Hand[] hands)
    {
        private readonly Node3D torso = model.GetNode<Node3D>("Body");
        private readonly Node3D head = model.GetNode<Node3D>("Head");
        private readonly Node3D belt = model.GetNode<Node3D>("Belt");
        private readonly Node3D[] upper = [model.GetNode<Node3D>("LeftSleeve"), model.GetNode<Node3D>("RightSleeve")];
        private readonly Node3D[] lower = [model.GetNode<Node3D>("LeftGlove"), model.GetNode<Node3D>("RightGlove")];
        private readonly Node3D[] thigh = [model.GetNode<Node3D>("LeftThigh"), model.GetNode<Node3D>("RightThigh")];
        private readonly Node3D[] calf = [model.GetNode<Node3D>("LeftCalf"), model.GetNode<Node3D>("RightCalf")];
        private readonly Node3D[] boot = [model.GetNode<Node3D>("LeftBoot"), model.GetNode<Node3D>("RightBoot")];

        private int Select(ObjectEvent? action, float age, ReadOnlySpan<ComponentState> components)
        {
            int usable = -1;
            for (int i = 0; i < hands.Length; i++)
            {
                if (age < .89f && action?.MountId == hands[i].Id) return i;
                if (usable >= 0) continue;
                if (components.IsEmpty) usable = i;
                foreach (ref readonly var c in components)
                    if (c.MountId == hands[i].Id && !c.Damaged && (c.Total == 0 || c.Remaining > 0))
                        usable = i;
            }
            return usable < 0 && hands.Length > 0 ? 0 : usable;
        }

        public void Pose(Unit state, float drive, float time, float phase, ObjectEvent? action,
            ReadOnlySpan<ComponentState> components)
        {
            bool down = state.Mode is Activity.Disabled or Activity.Lost;
            bool aiding = state.Mode is Activity.Rescue or Activity.Supply;
            bool active = state.Mode == Activity.Engage;
            float age = action is { } e && !down ? time - .1f*e.Tick : 10;
            float release = Mathf.SmoothStep(-.1f, 0, age);
            float plant = action?.Kind == "plant" ? release * (1 - Mathf.SmoothStep(.31f, 1.17f, age)) : 0;
            float toss = action is { Kind: "throw", Family: "grenade" or "smoke" or "flare" }
                ? release * (1 - Mathf.SmoothStep(.25f, .79f, age)) : 0;
            float free = Mathf.Max(plant, toss);
            model.Transform = Transform3D.Identity;
            VehicleModels.March(model, state.Pose.Distance + phase * 2, Mathf.Min(1, drive * 1.65f) * (1 - plant),
                down ? 0 : time + phase, aiding ? .34f : 0);
            if (free > 0)
            {
                if (plant > 0) Crouch(plant);
                float twist = toss * Mathf.Lerp(-.45f, .49f, Mathf.SmoothStep(-.06f, .29f, age));
                torso.Basis = new Basis(Vector3.Up,twist) * torso.Basis *
                    new Basis(Vector3.Back, -.98f*plant - .14f*toss);
                head.Position = torso.Transform * new Vector3(.027f,.60f,0);
                head.RotateZ(-.59f*plant);
            }
            int held = Select(action, age, components);
            float kick = state.LastShot > 0 && !down
                ? Mathf.Clamp(1 - (time * 10 - state.LastShot) * .65f, 0, 1) * (1-free) : 0;
            int slung = 0;
            for (int i=0; i<hands.Length; i++)
            {
                var hand = hands[i];
                var prop = hand.Prop;
                if (i != held)
                {
                    prop.Visible = slung++ == 0;
                    if (prop.Visible)
                        prop.Transform = torso.Transform * (hand.Family == "pistol"
                            ? new Transform3D(new Basis(Vector3.Back, -1.22f), new(-.075f, .056f, .211f))
                            : new Transform3D(new Basis(Vector3.Back, 1.34f), new(-.204f, .295f, .23f)));
                    continue;
                }
                bool pistol = hand.Family == "pistol";
                bool aim = active || age is >= 0 and < .63f;
                prop.Visible = true;
                var axis = new Basis(Vector3.Up, Mathf.Lerp(aim ? .18f : .69f, 1.28f, free)) *
                    new Basis(Vector3.Back, Mathf.Lerp(aim ? .09f : -.33f, -.64f, free) + .075f*kick);
                var grip = new Vector3((pistol ? .446f : .262f) - .04f*kick, aim ? .457f : .34f, .082f);
                prop.Transform = torso.Transform * new Transform3D(axis, grip.Lerp(new(.221f,.295f,.034f),free));
            }
            if (held >= 0 || free > 0)
                for (int i = 0; i < 2; i++)
                {
                    int side = i*2 - 1;
                    var shoulder = torso.Transform * new Vector3(.006f,.516f,side*.208f);
                    var palm = shoulder + new Vector3(.127f,-.591f,0);
                    if (held >= 0)
                    {
                        var hand = hands[held];
                        float fore = hand.Family switch { "pistol" => .035f, "smg" => .181f, _ => .246f };
                        palm = hand.Prop.Transform * new Vector3(side < 0 ? fore : .01f, -.061f, 0);
                    }
                    if (side > 0)
                    {
                        float swing = Mathf.Lerp(1.04f, -.83f, Mathf.SmoothStep(-.071f, .37f, age));
                        var arc = new Vector3(.586f*Mathf.Cos(swing), .586f*Mathf.Sin(swing), .055f);
                        palm = palm.Lerp(shoulder + arc,toss);
                        palm = palm.Lerp(new(.61f,.077f,.208f),plant);
                    }
                    Joint(upper[i], lower[i], shoulder, palm, new(-.3f,-1,side*.51f), .308f, .335f);
                }
            if (active) head.RotateZ(.045f);
            if (down)
            {
                float fall = Mathf.SmoothStep(0, .47f, time - state.DisabledAt * .1f);
                model.Transform = new(new Basis(Vector3.Right, 1.49f * fall), new(0, .25f * fall, -.81f * fall));
            }
        }

        private void Crouch(float weight)
        {
            belt.Position = belt.Position.Lerp(new(-.093f,.411f,0), weight);
            torso.Position = belt.Position;
            for (int i=0; i<2; i++)
            {
                int side = i*2 - 1;
                var hip = belt.Position + belt.Basis.Z * (.097f*side);
                boot[i].Position += new Vector3(-side*.131f, 0, side*.022f) * weight;
                Joint(thigh[i], calf[i], hip, boot[i].Position, Vector3.Right, .439f, .425f);
            }
        }

        private static void Joint(Node3D upper, Node3D lower, Vector3 origin, Vector3 target,
            Vector3 bend, float a, float b)
        {
            var delta = target - origin;
            var direction = delta.Normalized();
            var normal = (bend - direction*direction.Dot(bend)).Normalized();
            float reach = Mathf.Clamp(delta.Length(), .11f, a+b-.001f);
            float along = (reach*reach + a*a - b*b) / (2*reach);
            var joint = origin + along*direction + normal*Mathf.Sqrt(Mathf.Max(0, a*a - along*along));
            upper.Transform = Bone(origin,joint);
            lower.Transform = Bone(joint,origin + direction*reach);
        }

        private static Transform3D Bone(Vector3 from, Vector3 to)
        {
            var y = (from - to).Normalized();
            var x = y.Cross(Vector3.Back).Normalized();
            return new(new Basis(x, y, x.Cross(y)), from);
        }
    }
}
