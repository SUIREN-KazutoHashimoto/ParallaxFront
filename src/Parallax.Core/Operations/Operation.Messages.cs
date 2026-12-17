using System.Numerics;

namespace Parallax.Core.Operations;

public sealed partial class Operation
{
    // The private delivery service owns the address book. A receipt has no actor handle.
    private readonly record struct Receipt(Vector3 Marker, Domain Layer, int Observed, int Received);
    private struct Mail
    {
        public Receipt Pending, Delivered;
        public int SourceSlot;
    }
    private Mail[] mail = [];
    private struct Report
    {
        public int Due, Sent, Received;
    }
    private Report[] reports = [];

    // Team intelligence is a separate delayed channel. Silent units contribute no live count.
    private void PostReports()
    {
        for (int i = 0; i < Units.Length; ++i)
        {
            ref var r = ref reports[i];
            if (r.Due != 0 && r.Due <= Tick)
            {
                r.Received = r.Sent;
                r.Due = 0;
            }
            if (!linked[i] || r.Due != 0 || Tick % 10 != 0) continue;
            int state = Units[i].Mode switch { Activity.Home => 3, Activity.Disabled => 2, Activity.Lost => 0, _ => 1 };
            if (state == r.Received) continue;
            r.Sent = state;
            r.Due = Tick + Profiles[i].Delay;
        }
    }

    public (int Active,int Disabled,int Home) ReceivedCounts(int team)
    {
        if (team is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(team));
        int active = 0, disabled = 0, home = 0;
        for (int i = 0; i < reports.Length; i++)
            if (Roster[i].Team == team)
                switch (reports[i].Received)
                {
                    case 1: ++active; break;
                    case 2: ++disabled; break;
                    case 3: ++home; break;
                }
        return (active, disabled, home);
    }
    private readonly HashSet<int> haze = [];

    private Vector3 Centre(int i)
    {
        ref readonly var p = ref Units[i].Pose;
        float y = bodies[i].Domain switch
        {
            Domain.Ground => Terrain.Height(p.X, p.Z) + (bodies[i].Kind == Kind.Infantry ? 1.1f : 1.6f),
            Domain.Sea => bodies[i].Kind == Kind.Warship ? 5 : 2.5f,
            Domain.Air when bodies[i].Kind is Kind.Helicopter or Kind.Tilt => Terrain.Height(p.X,p.Z) + p.Y,
            _ => p.Y
        };
        return new(p.X,y,p.Z);
    }

    private void ObserveObjects()
    {
        // A smoky board cell suppresses new visual messages until it clears.
        haze.Clear();
        foreach (var f in flights)
            if (f.Body.Mode == Stage.Cloud)
                haze.Add(Sector(Domain.Ground, new Motion { X = f.Body.P.X, Z = f.Body.P.Z }));
        for (int i = 0; i < Units.Length; ++i)
        {
            ref var u = ref Units[i];
            if (!Active(u) || !CanFight(i) || u.DispatchAt != 0 || Profiles[i].Strength == 0 || u.Withdrawal) continue;
            var layer = bodies[i].Domain;
            int own = 1 << (int)layer;
            int sensor = -1, layers = v3 ? 0 : own, missileLayers = 0;
            // A fitted child belongs to the payload, not to the parent vehicle's receiver.
            for (int k = first[i]; k < first[i+1]; k++)
            {
                if (!Enabled(k)) continue;
                var family = sockets[k].Part.Family;
                if ((family is "radar" or "sonar" or "optics") && sockets[k].Parent == -1 &&
                    (!v3 || sensor < 0 || sockets[sensor].Part.Family != "radar")) sensor = k;
                if (v3 && sockets[k].Pool == Resource.Magazine) layers |= own;
                if (slots[k].Remaining == 0) continue;
                missileLayers |= family switch
                {
                    "aam" or "sam" => 1 << (int)Domain.Air,
                    "ssm" or "agm" => 1 << (int)Domain.Ground,
                    "asm" => 1 << (int)Domain.Sea,
                    _ => 0
                };
                if (v3 && sockets[k].Pool == Resource.Special && !Missile(family)) layers |= own;
            }
            // Everyone has a short-range game sight. Extra board layers require a receiver.
            layers |= missileLayers;
            if (sensor < 0) layers &= own;
            int other = -1;
            float best = float.MaxValue;
            var eye = v3 ? Centre(i) : default;
            for (int band = 0; band < 4; ++band)
            {
                if ((layers & (1 << band)) == 0) continue;
                int range = v3 ? Sight(bodies[i], sensor < 0 ? null : sockets[sensor].Part.Family,
                    (missileLayers & (1 << band)) != 0) : 96;
                int span = (range + 63) / 64;
                float limit = Math.Min(best, range * range);
                int centre = Sector((Domain)band, u.Pose);
                for (int dz = -span; dz <= span; ++dz)
                for (int dx = -span; dx <= span; ++dx)
                {
                    if ((uint)((centre & 63) + dx) >= 64 || (uint)(((centre >> 6) & 63) + dz) >= 64) continue;
                    int cell = centre + dz * 64 + dx;
                    if (haze.Contains(cell)) continue;
                    for (int j = heads[cell]; j >= 0; j = next[j])
                    {
                        if (Roster[j].Team == Roster[i].Team || Relief(j) || !Deployed(j)) continue;
                        float distance = Gap(u.Pose, Units[j].Pose);
                        if (distance >= limit) continue;
                        if (v3)
                        {
                            distance += Sq(Centre(j).Y - eye.Y);
                            if (distance >= limit) continue;
                        }
                        other = j;
                        limit = best = distance;
                    }
                }
            }
            if (other < 0 && u.Contact < 0) continue;
            u.Dispatch = other;
            u.ReportedAt = Tick;
            u.DispatchAt = Tick + Profiles[i].Delay;
            mail[i].SourceSlot = sensor;
            mail[i].Pending = other < 0 ? default : new(Centre(other), bodies[other].Domain, Tick, u.DispatchAt);
        }
    }

    private void Deliver(int i)
    {
        ref var packet = ref mail[i];
        if (packet.SourceSlot >= 0 && !Enabled(packet.SourceSlot))
        {
            Units[i].Dispatch = -1;
            packet.Pending = default;
        }
        packet.Delivered = packet.Pending;
        packet.Pending = default;
        if (packet.SourceSlot >= 0 && Enabled(packet.SourceSlot))
            slots[packet.SourceSlot].Received = Tick;
    }

    // Private per-object delivery queue. A detached component sees only the delivered marker.
    private struct Courier
    {
        public int Address, Due;
        public Receipt Pending;
    }
    private Receipt Route(ref Courier route, in Piece piece)
    {
        if (piece.Receiver == 0) return default;
        Receipt delivered = default;
        if (route.Due != 0 && route.Due <= Tick)
        {
            delivered = route.Pending;
            route.Pending = default;
            route.Due = 0;
        }
        if (route.Due == 0 && (v3 || (Tick - piece.Born) % 3 == 0) && route.Address >= 0)
        {
            int subject = route.Address;
            if (Active(Units[subject]) && Deployed(subject) &&
                (!v3 || Vector3.DistanceSquared(piece.P, Centre(subject)) <= Sq(1800)) &&
                !haze.Contains(Sector(bodies[subject].Domain, Units[subject].Pose)))
            {
                route.Due = Tick + piece.Receiver;
                route.Pending = new(Centre(subject), bodies[subject].Domain, Tick, route.Due);
            }
        }
        return delivered;
    }
}
