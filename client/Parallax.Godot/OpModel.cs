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
    private readonly Node3D? pack, payload, beacon;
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
            var carried = VehicleModels.OpCarry(fit, team, finish);
            if (carried != null) model.AddChild(carried);
            walker = new(model, carried);
        }
        (payload, beacon) = VehicleModels.OpAttachment(model, fit, team, finish, layer);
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

    public void Pose(Unit state, float time)
    {
        var m = state.Pose;
        bool wreck = state.Mode is Activity.Disabled or Activity.Lost;
        if (wreck != damaged)
        {
            damaged = wreck;
            foreach (var (node, material) in skins)
                node.MaterialOverride = damaged ? VehicleModels.OpScorch(finish) : material;
        }
        float drive = wreck ? 0 : Mathf.Clamp(m.Speed / body.Speed, 0, 1);
        float steering = Mathf.Clamp(m.Bank * 13f, -1, 1);
        float distance = m.Distance / length;
        float clock = wreck ? 0 : time + phase;
        if (payload != null) payload.Visible = preview || (body.Kind is Kind.Jet or Kind.Delta or Kind.Sweep or Kind.Twin
            ? state.Ammo > 0 : state.Reserve > 0);
        if (beacon != null) beacon.Visible = !wreck && (state.Passengers > 0 || state.Mode is Activity.Rescue or Activity.Supply);
        switch (body.Kind)
        {
            case Kind.Infantry:
                walker!.Pose(state, drive, time, phase);
                if (pack != null) VehicleModels.PoseCargoKit(pack);
                break;
            case Kind.LightTank or Kind.Tank or Kind.HeavyTank:
                VehicleModels.RollArmor(model, true, distance, steering, Vector4.Zero);
                Dust(clock, steering, drive);
                break;
            case Kind.Four or Kind.Six or Kind.Eight:
                Axles(distance, steering, true);
                Dust(clock, steering, drive);
                break;
            case Kind.Truck: VehicleModels.Suspension(model, Vector4.Zero, distance / .427f, steering * .34f); break;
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
                wheels.SetInstanceTransform(i++, new(rotate, new(x, radius, side * (armored ? 1.17f : .853f))));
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

    // The inherited gait solves both knees against a flat contact plane. Re-solve the
    // shoulders and elbows here so both gloves stay with the carried object during a stride.
    private sealed class WalkerPose(Node3D model, Node3D? prop)
    {
        private readonly Node3D torso = model.GetNode<Node3D>("Body");
        private readonly Node3D head = model.GetNode<Node3D>("Head");
        private readonly Node3D[] upper = [model.GetNode<Node3D>("LeftSleeve"), model.GetNode<Node3D>("RightSleeve")];
        private readonly Node3D[] lower = [model.GetNode<Node3D>("LeftGlove"), model.GetNode<Node3D>("RightGlove")];

        public void Pose(Unit state, float drive, float time, float phase)
        {
            bool down = state.Mode is Activity.Disabled or Activity.Lost;
            bool aiding = state.Mode is Activity.Rescue or Activity.Supply;
            bool active = state.Mode == Activity.Engage;
            model.Transform = Transform3D.Identity;
            VehicleModels.March(model, state.Pose.Distance + phase * 2, Mathf.Min(1, drive * 1.65f),
                down ? 0 : time + phase, aiding ? .34f : 0);
            if (prop != null)
            {
                float kick = state.LastShot > 0 ? Mathf.Clamp(1 - (time * 10 - state.LastShot) * .65f, 0, 1) : 0;
                var axis = new Basis(Vector3.Up, active ? .28f : .69f) *
                    new Basis(Vector3.Back, (active ? .085f : -.33f) + .075f * kick);
                prop.Transform = torso.Transform * new Transform3D(axis,
                    new(.262f - .04f * kick, active ? .457f : .34f, .098f));
                for (int i = 0; i < 2; i++)
                {
                    int side = i * 2 - 1;
                    var shoulder = torso.Transform * new Vector3(.006f, .516f, side * .208f);
                    var palm = prop.Transform * new Vector3(side < 0 ? .246f : .01f, -.061f, 0);
                    var delta = palm - shoulder;
                    var forward = delta.Normalized();
                    var outwards = new Vector3(-.3f, -1, side * .51f);
                    var normal = (outwards - forward * forward.Dot(outwards)).Normalized();
                    float reach = Mathf.Clamp(delta.Length(), .11f, .642f);
                    float along = (reach * reach + .308f * .308f - .335f * .335f) / (2 * reach);
                    var elbow = shoulder + along * forward +
                        normal * Mathf.Sqrt(Mathf.Max(0, .308f * .308f - along * along));
                    upper[i].Transform = Bone(shoulder, elbow);
                    lower[i].Transform = Bone(elbow, palm);
                }
            }
            if (active) head.RotateZ(.045f);
            if (down)
            {
                float fall = Mathf.SmoothStep(0, .47f, time - state.DisabledAt * .1f);
                model.Transform = new(new Basis(Vector3.Right, 1.49f * fall), new(0, .25f * fall, -.81f * fall));
            }
        }

        private static Transform3D Bone(Vector3 from, Vector3 to)
        {
            var y = (from - to).Normalized();
            var x = y.Cross(Vector3.Back).Normalized();
            return new(new Basis(x, y, x.Cross(y)), from);
        }
    }
}
