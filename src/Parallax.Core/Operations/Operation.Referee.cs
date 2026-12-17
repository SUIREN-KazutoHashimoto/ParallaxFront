namespace Parallax.Core.Operations;

public sealed partial class Operation
{
    // Encounter cells and matches are referee-only. Mailboxes receive a receipt after a delay.
    private static int Sector(Domain d, in Motion m) =>
        ((int)d * 64 + Math.Clamp((int)m.Z >> 6, 0, 63)) * 64 + Math.Clamp((int)m.X >> 6, 0, 63);

    private void Partition()
    {
        Array.Fill(heads, -1);
        for (int i = 0; i < Units.Length; i++)
        {
            if (!Active(Units[i]) || !Deployed(i)) continue;
            int k = Sector(bodies[i].Domain, Units[i].Pose);
            next[i] = heads[k];
            heads[k] = i;
        }
    }

    // Non-scoring relief vehicles remain available for civilian-style recovery gameplay.
    private bool Relief(int i) => v2 ? reliefAtStart[i] : Profiles[i].Strength == 0 && Profiles[i].Seats > 0;

    private void Observe()
    {
        for (int i = 0; i < Units.Length; i++)
        {
            ref Unit u = ref Units[i];
            if (!Active(u) || u.DispatchAt > 0 || Profiles[i].Strength == 0 || u.Withdrawal) continue;
            int cell = Sector(bodies[i].Domain, u.Pose);
            float best = 0;
            int other = -1;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if ((uint)((cell & 63) + dx) >= 64 || (uint)(((cell >> 6) & 63) + dz) >= 64) continue;
                for (int j = heads[cell + dz * 64 + dx]; j != -1; j = next[j])
                {
                    if (Roster[j].Team == Roster[i].Team || Relief(j)) continue;
                    float distance = Gap(u.Pose, Units[j].Pose);
                    if (distance >= 96 * 96 || (other >= 0 && distance >= best)) continue;
                    best = distance; other = j;
                }
            }
            // Include an explicit empty delivery when a previously known contact has elapsed.
            if (other == -1 && u.Contact == -1) continue;
            u.Dispatch = other;
            u.ReportedAt = Tick;
            u.DispatchAt = Tick + Profiles[i].Delay;
        }
    }

    private void Resolve()
    {
        // Freeze the batch before applying any damage. The choices cannot observe the other side's votes.
        for (int i = 0; i < Units.Length; ++i)
        {
            ref Unit u = ref Units[i];
            if (u.Mode != Activity.Engage || Tick - u.LastShot < 27 + i % 17) continue;
            int j = u.Contact;
            if (j < 0 || !Active(Units[j]) || Gap(u.Pose, Units[j].Pose) > 108 * 108) continue;
            u.Other = j;
            u.LastShot = Tick;
            u.Ammo--;
            int amount = Math.Max(3, 9 + Profiles[i].Strength - Profiles[j].Armor + (Tick+i)%4);
            damage[j] += amount;
            Events.Add(new(Tick, "impact", i, j, amount));
        }
        ApplyDamage();
    }

    private void ApplyDamage()
    {
        for (int j = 0; j < Units.Length; ++j)
        {
            if (damage[j] == 0) continue;
            ref Unit u = ref Units[j];
            u.Hp = Math.Max(0, u.Hp - damage[j]); damage[j] = 0;
            u.LastHit = Tick;
            ++u.Hits;
            if (v2 && u.Hp < 65 && u.Hits % 3 == 0) DamageComponent(j);
            if (u.Hp is > 0 and < 50 && u.Medicine > 0)
            {
                if (v2) SpendResource(j, Resource.Aid, 1);
                u.Medicine--; u.Hp += 6;
                Events.Add(new(Tick, "aid", j, Count:1));
            }
            if (u.Hp != 0) continue;
            int lost = (j * 31L + Tick + Scenario.Seed) % 4 == 0 ? u.Crew : 0;
            u.Dead += lost; u.Crew -= lost;
            if (Roster[j].Team == 0) Alive -= lost;
            u.DisabledAt = Tick; u.Task = -1;
            u.Pose.Speed = 0;
            u.Mode = u.Crew + u.Passengers == 0 ? Activity.Lost : Activity.Disabled;
            Events.Add(new(Tick, u.Mode == Activity.Lost ? "lost" : "disable", j, Count:lost));
        }
    }

    private void Service()
    {
        for (int i = 0; i < Units.Length; i++)
        {
            ref Unit supplier = ref Units[i];
            if (!Active(supplier) || !CanFight(i) || supplier.Reserve == 0) continue;
            int sector = Sector(bodies[i].Domain, supplier.Pose);
            for (int j = heads[sector]; j != -1 && supplier.Reserve > 0; j = next[j])
            {
                if (Roster[i].Team != Roster[j].Team || Profiles[j].Strength == 0) continue;
                ref Unit receiver = ref Units[j];
                int missing = Profiles[j].Ammo - receiver.Ammo;
                if (missing <= 0 || Gap(supplier.Pose,receiver.Pose) > 36 * 36) continue;
                int count = Math.Min(supplier.Reserve, missing);
                if (v2)
                {
                    count = Resupply(j, count);
                    if (count == 0) continue;
                    SpendResource(i, Resource.Reserve, count);
                }
                receiver.Ammo += count;
                supplier.Reserve -= count;
                Events.Add(new(Tick,"supply",i,j,count));
            }
        }
    }

    // Rescue requests are posted by disabled assets. A transport only receives the pickup location
    // through its dispatch component; it cannot inspect passengers, losses or the shared queue.
    private readonly List<int> carriers = [];
    private void DispatchRescue()
    {
        carriers.Clear();
        for (int j=0; j<Units.Length; j++)
            if (Profiles[j].Seats > 0 && linked[j] && Active(Units[j]) &&
                (CanFight(j) || (v3 && books[j].Duty == Duty.Inbound && Units[j].Withdrawal))) carriers.Add(j);
        for (int i = 0; i < Units.Length; i++)
        {
            ref var request = ref Units[i];
            if (request.Mode != Activity.Disabled || request.Crew + request.Passengers == 0 ||
                (bodies[i].Domain == Domain.Air && request.Pose.Y > 0)) continue;
            if (request.Source >= 0 && Active(Units[request.Source]) && (Units[request.Source].Task == i || Units[request.Source].PendingPickup == i + 1)) continue;
            if (Tick - request.DisabledAt < (support[Roster[i].Team] ? 5 : 24)) continue;
            // Retry unmatched requests at low cadence rather than scanning the full roster per frame.
            if (Tick - request.DisabledAt > 30 && (Tick / 5 + i) % 10 != 0) continue;
            int carrier = -1;
            float best = float.MaxValue;
            foreach (int j in carriers)
            {
                if (Roster[j].Team != Roster[i].Team) continue;
                ref var u = ref Units[j];
                if (!Active(u) || u.Task >= 0 || u.PendingPickup > 0 || FreeSeats(j) <= 0 ||
                    (bodies[j].Domain == Domain.Air && bodies[j].Kind is not (Kind.Helicopter or Kind.Tilt))) continue;
                if (bodies[j].Domain != Domain.Air && (bodies[j].Domain == Domain.Ground) != (request.Pose.Z <= 2560))
                    continue;
                float distance = Gap(u.Pose, request.Pose);
                if (distance >= best) continue;
                best = distance; carrier = j;
            }
            if (carrier < 0) continue;
            request.Source = carrier;
            ref var bus = ref Units[carrier];
            bus.PendingPickup = i + 1;
            bus.DeliveryTick = Tick + Profiles[carrier].Delay;
            bus.PickupX = request.Pose.X; bus.PickupZ = request.Pose.Z;
        }
    }

    private int FreeSeats(int i) => Profiles[i].Seats - Units[i].Passengers -
        Math.Min(Profiles[i].Seats / 2, Units[i].Reserve / 10);

    private bool Receive(int i, int j)
    {
        ref Unit target = ref Units[j];
        ref Unit bus = ref Units[i];
        if (target.Mode != Activity.Disabled || target.Source != i) return true;
        if (Gap(bus.Pose, target.Pose) > 12 * 12 || bodies[i].Domain == Domain.Air && bus.Pose.Y > 9) return false;
        int count = Math.Min(FreeSeats(i), target.Crew + target.Passengers);
        if (count < 1) return true;
        int crew = Math.Min(count, target.Crew);
        target.Crew -= crew;
        target.Passengers -= count - crew;
        bus.Passengers += count;
        if (bodies[j].Kind == Kind.Infantry) target.Carrier = i;
        target.Source = -1;
        Events.Add(new(Tick, "pickup", i, j, count));
        return true;
    }
}
