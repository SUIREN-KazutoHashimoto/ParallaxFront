using Godot;
using Parallax.Core.Operations;

namespace Parallax.Client;

internal sealed partial class OpPopulation
{
    // A figure represents the visible transfer event. It isn't a selectable
    // unit and never needs the passenger's old position or identity.
    private sealed record Transfer(Entry Vehicle, Node3D Root, OpModel? Parked, OpModel Person, Node3D Step);
    private readonly Dictionary<int, Transfer> transfers = [];
    private readonly HashSet<int> transferring = [];

    private static bool ProjectedCarrier(VisibleUnit[] units, int id, out VisibleUnit carrier)
    {
        // Filtered projections retain ascending indices, with gaps.
        int lo = 0, hi = units.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (units[mid].Index < id) lo = mid + 1;
            else hi = mid;
        }
        carrier = lo < units.Length ? units[lo] : default;
        return lo < units.Length && carrier.Index == id;
    }

    private Transfer AddTransfer(Entry vehicle, bool home)
    {
        var root = new Node3D { Name = "Transfer" };
        var person = new OpModel(new Entry("Crew", vehicle.Team, Kind.Infantry, 0, 0, []));
        root.AddChild(person.Root);
        // Home vehicles have already left the selectable population.
        OpModel? parked = home ? new OpModel(vehicle) : null;
        if (parked != null) root.AddChild(parked.Root);
        var step = new MeshInstance3D
        {
            Name = "Footboard", Mesh = new BoxMesh { Size = new(.5f, .055f, .76f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new("434b41"), Roughness = .88f }
        };
        root.AddChild(step);
        world.AddChild(root);
        return new(vehicle, root, parked, person, step);
    }

    private void RemoveTransfer(int id)
    {
        if (!transfers.Remove(id, out var old)) return;
        old.Root.Visible = false;
        old.Root.QueueFree();
    }

    private void Transfers(OpView view, Vector3 eye, float time)
    {
        transferring.Clear();
        // Newest visible event wins when a vehicle collects several people.
        for (int i = view.Events.Length - 1; view.V2 && i >= 0 && transferring.Count < 4; i--)
        {
            var e = view.Events[i];
            if (e.Kind is not ("pickup" or "home") || e.Count <= 0 || transferring.Contains(e.Actor)) continue;
            bool home = e.Kind == "home";
            float age = Mathf.Max(0, time - .1f * e.Tick);
            if (age > (home ? 2.25f : .92f) || !ProjectedCarrier(view.Units, e.Actor, out var u)) continue;
            var kind = u.Entry.Kind;
            if (kind is < Kind.Four or > Kind.Recovery || u.State.Carrier != -1 || Down(u.State) ||
                home != (u.State.Mode == Activity.Home) || eye.DistanceSquaredTo(Point(u)) > 42 * 42) continue;
            var tr = detailed.TryGetValue(e.Actor, out var live)
                ? live.Model.Root.Transform : Orient(kind, u.State, Point(u), time);
            // +X points into the rear hatch on armoured carriers and into the
            // side door on the utility cab. Dimensions follow the body scales.
            float rear = kind switch { Kind.Four => 2.32f, Kind.Six => 2.76f, Kind.Eight => 3.26f, _ => 0 };
            float size = kind is Kind.Transport or Kind.Recovery ? 1.22f : 1;
            var entry = rear > 0 ? tr * new Vector3(-rear,0,0) : tr * (new Vector3(-.15f,0,.94f) * size);
            var inward = rear > 0 ? tr.Basis.X : -tr.Basis.Z;
            var facing = new Basis(Vector3.Up, -Mathf.Atan2(inward.Z, inward.X));
            var footboard = entry - inward * .24f + Vector3.Up * (.4f * size);
            // A moving pickup begins on the step. At home the crew steps down
            // and walks out over the rendered relief. All motion is seekable.
            float walk = home ? Mathf.SmoothStep(.12f, 2.25f, age) : 0;
            float climb = home ? 1 - Mathf.SmoothStep(.19f, .81f, age) : Mathf.SmoothStep(0, .92f, age);
            float run = home ? 2.58f * walk : .14f - .28f * climb;
            var at = footboard - facing.X * run;
            if (at.Z >= Formation.Coast) continue;
            if (home) at.Y = Mathf.Lerp(OpLandscape.Height(at.X, at.Z), footboard.Y, climb);

            transferring.Add(e.Actor);
            if (!transfers.TryGetValue(e.Actor, out var rig) || !ReferenceEquals(rig.Vehicle, u.Entry)
                || home != (rig.Parked != null))
            {
                RemoveTransfer(e.Actor);
                transfers[e.Actor] = rig = AddTransfer(u.Entry, home);
            }
            if (rig.Parked != null)
            {
                rig.Parked.Root.Transform = tr;
                rig.Parked.Pose(u.State, time, u.Components);
            }
            rig.Step.Transform = new(facing, footboard - Vector3.Up * .028f);
            var turn = home ? new Basis(Vector3.Up, Mathf.Pi) : new Basis(Vector3.Back, -.083f * climb);
            rig.Person.Root.Transform = new(facing * turn, at);
            float stride = home ? run : .65f * climb;
            float speed = home ? Mathf.Sin(Mathf.Pi * walk) * 2.1f : 1.15f;
            rig.Person.Pose(new Unit { Hp = 100, Pose = new() { Distance = stride, Speed = speed } }, time);
        }
        retiring.Clear();
        foreach (int id in transfers.Keys)
            if (!transferring.Contains(id)) retiring.Add(id);
        foreach (int id in retiring) RemoveTransfer(id);
    }
}
