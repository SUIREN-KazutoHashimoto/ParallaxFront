namespace Parallax.Core.Operations;

public sealed partial class Operation
{
    // Referee-only contact resolution. These scratch buffers are fully rebuilt from the current
    // poses each tick. They carry no contact knowledge into a controller, snapshot or replay.
    private Contacts? contacts;

    private sealed class Contacts(int count)
    {
        internal const int LandShift = 3, SeaShift = 6;
        internal const int LandWidth = Formation.MapSize >> LandShift;
        internal const int LandRows = Formation.Coast >> LandShift;
        internal const int SeaWidth = Formation.MapSize >> SeaShift;
        internal const int SeaStart = LandWidth * LandRows;
        internal readonly int[] Heads = new int[SeaStart + SeaWidth * SeaWidth];
        internal readonly int[] Cells = new int[count];
        internal readonly int[] Links = new int[count];
        internal readonly Footprint[] Hulls = new Footprint[count];
        internal readonly (float X, float Z)[] Impulse = new (float, float)[count];
    }

    // A circular footprint for people and a rounded hull aligned with chassis yaw for vehicles.
    private readonly record struct Footprint(float Radius, float Extension, float ForwardX, float ForwardZ, float Weight)
    {
        public float Reach(float nx, float nz) =>
            Radius + Extension * MathF.Abs(nx * ForwardX + nz * ForwardZ);

        public static Footprint For(Kind kind, float yaw, bool mobile)
        {
            (float width, float length, float inverseMass) = kind switch
            {
                Kind.Infantry => (.36f, .36f, 1f),
                Kind.LightTank => (1.5f, 2.8f, .08f),
                Kind.Tank => (1.7f, 3.3f, .06f),
                Kind.HeavyTank => (2f, 3.8f, .05f),
                Kind.Four => (1.15f, 2.2f, .17f),
                Kind.Six => (1.3f, 2.7f, .14f),
                Kind.Eight => (1.4f, 3.2f, .12f),
                Kind.Truck => (1f, 2.25f, .18f),
                Kind.Warship => (3.25f, 14f, .08f),
                Kind.Support => (4f, 17f, .07f),
                Kind.Boat => (1.8f, 4.5f, .25f),
                _ => (1.25f, 3.35f, .15f)
            };
            var forward = Movement.Direction(yaw);
            return new(width, length - width, forward.X, forward.Z, mobile ? inverseMass : 0);
        }
    }

    private void SettleMotion()
    {
        var map = contacts ??= new Contacts(Units.Length);
        // Cells are at least as wide as two complete half-hulls. Examine each pair once, in
        // stable roster order, and accumulate corrections before mutating either participant.
        for (int i = 0; i < Units.Length; ++i)
        {
            ref readonly var u = ref Units[i];
            var body = bodies[i];
            map.Hulls[i] = default;
            if (body.Domain is not (Domain.Ground or Domain.Sea) || u.Mode == Activity.Home ||
                (!Active(u) && body.Kind == Kind.Infantry)) continue;
            bool sea = body.Domain == Domain.Sea;
            int shift = sea ? Contacts.SeaShift : Contacts.LandShift;
            int columns = sea ? Contacts.SeaWidth : Contacts.LandWidth;
            int rows = sea ? Contacts.SeaWidth : Contacts.LandRows;
            int start = sea ? Contacts.SeaStart : 0;
            int x = Math.Min((int)u.Pose.X >> shift, columns - 1), z = Math.Min((int)u.Pose.Z >> shift, rows - 1);
            var hull = Footprint.For(body.Kind, u.Pose.Yaw, Active(u) && Deployed(i));
            map.Hulls[i] = hull;
            map.Impulse[i] = default;

            for (int row = Math.Max(0, z - 1); row <= Math.Min(rows - 1, z + 1); row++)
            for (int col = Math.Max(0, x - 1); col <= Math.Min(columns - 1, x + 1); col++)
            for (int j = map.Heads[start + row * columns + col] - 1; j >= 0; j = map.Links[j])
            {
                ref readonly Unit v = ref Units[j];
                var other = map.Hulls[j];
                float dx = u.Pose.X - v.Pose.X, dz = u.Pose.Z - v.Pose.Z;
                float d2 = dx * dx + dz * dz;
                if (d2 >= Sq(hull.Radius + hull.Extension + other.Radius + other.Extension)) continue;
                float weight = hull.Weight + other.Weight;
                if (weight == 0) continue;
                float d = MathF.Sqrt(d2);
                float nx = d > 0 ? dx / d : 0, nz = d > 0 ? dz / d : 1;
                float separation = hull.Reach(nx, nz) + other.Reach(nx, nz);
                // Allow a rescue vessel to draw alongside a disabled ship.
                if (sea && (u.Task == j || v.Task == i)) separation = Math.Min(separation, 10);
                float penetration = separation - d;
                if (penetration <= 0) continue;
                float k = penetration / weight;
                map.Impulse[i].X += nx * k * hull.Weight;
                map.Impulse[i].Z += nz * k * hull.Weight;
                map.Impulse[j].X -= nx * k * other.Weight;
                map.Impulse[j].Z -= nz * k * other.Weight;
                if (hull.Weight == 0 || other.Weight == 0)
                {
                    // Preserve motion along the edge of a wreck. In a nearly head-on impact,
                    // use the same passing side for both directions of travel.
                    int mobile = hull.Weight == 0 ? j : i;
                    var mover = map.Hulls[mobile];
                    float tangent = mover.ForwardZ * nx - mover.ForwardX * nz;
                    float side = Math.Abs(tangent) < .08f ? (mobile == i ? 1 : -1) : tangent;
                    float slide = MathF.CopySign(Math.Min(penetration, Units[mobile].Pose.Speed * .07f), side);
                    map.Impulse[mobile].X -= nz * slide;
                    map.Impulse[mobile].Z += nx * slide;
                }
            }
            int slot = start + z * columns + x;
            map.Cells[i] = slot;
            map.Links[i] = map.Heads[slot] - 1;
            map.Heads[slot] = i + 1;
        }
        for (int i = 0; i < Units.Length; ++i)
        {
            var h = map.Hulls[i];
            if (h.Radius == 0) continue;
            ref var m = ref Units[i].Pose;
            bool sea = bodies[i].Domain == Domain.Sea;
            map.Heads[map.Cells[i]] = 0;
            if (h.Weight == 0) continue;
            var (dx, dz) = map.Impulse[i];
            float shift = dx * dx + dz * dz;
            if (shift > 0)
            {
                // Limit the correction in a crowd. A densely packed group settles over several ticks.
                float amount = Math.Min(1, (h.Radius < 1 ? .32f : .85f) / MathF.Sqrt(shift));
                m.X += dx * amount;
                m.Z += dz * amount;
            }
            Terrain.ResolveFootprint(ref m, h.Reach(1, 0), h.Reach(0, 1), sea, h.ForwardX, h.ForwardZ);
        }
    }
}
