namespace Parallax.Core.Operations;

public sealed partial class Operation
{
    // Only the referee owns these ledgers. Mission clocks stop on recall; reserve for
    // the return trip is separate. All canonical fields are 32-bit values.
    private struct Logbook
    {
        public Duty Duty;
        public int Since, Start, Recalled, Sorties, Spent, SensorDue, RadioDue, Report;
    }

    private struct Account
    {
        public int Spent, Reports, LastReport, Patrol, Combat, Support;
    }

    private readonly record struct Assignment(bool Scout, int Sensor, int Radio, int Rate, int Capacity, bool Missiles);
    private Logbook[] books = [];
    private Account[] accounts = [];
    private Assignment[] duties = [];
    private bool Deployed(int i) => !v3 || books[i].Duty is Duty.Outbound or Duty.Field or Duty.Inbound;
    private bool CanFight(int i) => !v3 || books[i].Duty == Duty.Field;
    private int Allowance => Scenario.Budget * 1000;

    // Game credits, in thousandths per simulated second. Includes the fitted stores.
    public static int Upkeep(Entry entry, bool atBase)
    {
        bool scout = Formation.IsScout(entry);
        int equipment = Catalog.Evaluate(entry.Kind, entry.Gear).Cost - Catalog.Bodies[(int)entry.Kind].Price;
        int rate = entry.Kind switch
        {
            Kind.Infantry => scout ? 10 : 30,
            Kind.Jet or Kind.Twin or Kind.Delta or Kind.Sweep => scout ? 420 : 4800,
            Kind.Helicopter or Kind.Tilt or Kind.Cargo => 1440,
            Kind.Warship => 1200,
            Kind.Support or Kind.Sub => 720,
            Kind.Boat => 280,
            Kind.HeavyTank or Kind.Tank or Kind.LightTank => 320,
            _ => 160
        };
        // Keep the lightest scouts inexpensive without rounding their base fee to zero.
        rate += equipment / (entry.Kind == Kind.Infantry ? 10 : 2);
        return atBase ? Discount(rate) : rate;
    }

    private static int Discount(int rate) => Math.Max(1, (rate + 10) / 20);

    private void OpenBases()
    {
        accounts = new Account[2];
        books = new Logbook[Units.Length];
        duties = new Assignment[Units.Length];
        for (int i = 0; i < Units.Length; i++)
        {
            var e = Roster[i];
            bool scout = Formation.IsScout(e);
            int sensor = -1, radio = -1;
            bool missiles = false;
            for (int k = first[i]; k < first[i + 1]; k++)
            {
                string family = sockets[k].Part.Family;
                if (Missile(family)) missiles = true;
                if (sockets[k].Parent >= 0) continue;
                if (family == "radio") radio = k;
                if (family == (e.Kind == Kind.Infantry ? "optics" : "radar")) sensor = k;
            }
            int station = bodies[i].Domain switch
            {
                Domain.Air when scout => 100,
                Domain.Air when e.Kind is Kind.Helicopter or Kind.Tilt or Kind.Cargo => 150,
                Domain.Air => 75,
                Domain.Ground when e.Kind == Kind.Infantry => 1800,
                _ => 690
            };
            duties[i] = new(scout, sensor, radio, Upkeep(e, false), station, missiles);
            books[i].Duty = Duty.Standby;
            Units[i].Pose = new Motion
            {
                X = e.X, Z = e.Z, Yaw = e.Team == 0 ? 0 : MathF.PI,
                Y = bodies[i].Domain switch
                {
                    Domain.Air when e.Kind is not (Kind.Helicopter or Kind.Tilt) => Formation.RunwayHeight,
                    Domain.Sub => -9, _ => 0
                }
            };
        }
    }

    private int Rate(int i) => !Active(Units[i]) || accounts[Roster[i].Team].Spent >= Allowance
        ? 0 : Deployed(i) ? duties[i].Rate : Discount(duties[i].Rate);

    public Economy Costs(int team)
    {
        if (team is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(team));
        if (!v3) return new(team, 0, 0, 0, 0, 0, 0);
        int rate = 0, airborne = 0;
        for (int i = 0; i < Units.Length; ++i)
        {
            if (Roster[i].Team != team) continue;
            rate += Rate(i);
            if (bodies[i].Domain == Domain.Air && Deployed(i) && Active(Units[i])) ++airborne;
        }
        var a = accounts[team];
        return new(team, Allowance, a.Spent, rate, a.LastReport, a.Reports, airborne);
    }

    private int Remaining(int i)
    {
        ref var log = ref books[i];
        int end = log.Duty is Duty.Inbound or Duty.Servicing ? log.Recalled : Tick;
        if (Units[i].DisabledAt > 0) end = Math.Min(end, Units[i].DisabledAt);
        return log.Duty == Duty.Standby ? duties[i].Capacity :
            Math.Max(0, duties[i].Capacity - (end - log.Start) / 10);
    }

    private ServiceState Status(int i)
    {
        var l = books[i];
        return new(l.Duty, duties[i].Scout, l.Since, l.Report, l.Sorties, Remaining(i),
            duties[i].Capacity, Rate(i), l.Spent);
    }

    private void Bill()
    {
        for (int i = 0; i < Units.Length; ++i)
        {
            ref var balance = ref accounts[Roster[i].Team];
            int fee = Math.Min(Rate(i), Allowance - balance.Spent);
            books[i].Spent += fee;
            balance.Spent += fee;
        }
    }

    // Referee-side sampling. A contact is only a yes/no observation here. Neither a
    // target handle nor a coordinate is passed to dispatch, a planner or a pilot.
    private bool Detect(int i)
    {
        bool air = bodies[i].Domain == Domain.Air;
        int range = air ? 1050 : 330;
        ref readonly var pose = ref Units[i].Pose;
        if (!air && haze.Contains(Sector(Domain.Ground, pose))) return false;
        int left = Math.Max(0, (int)(pose.X - range) >> 6);
        int right = Math.Min(63, (int)(pose.X + range) >> 6);
        int top = Math.Max(0, (int)(pose.Z - range) >> 6);
        int bottom = Math.Min(63, (int)(pose.Z + range) >> 6);
        for (int layer = 0; layer <= (air ? (int)Domain.Sea : 0); ++layer)
        for (int row = top; row <= bottom; ++row)
        for (int col = left; col <= right; ++col)
        {
            int sector = (layer * 64 + row) * 64 + col;
            for (int j = heads[sector]; j >= 0; j = next[j])
            {
                if (Roster[i].Team == Roster[j].Team || haze.Contains(sector)) continue;
                if (Gap(pose, Units[j].Pose) <= Sq(range)) return true;
            }
        }
        return false;
    }

    private void SampleScouts()
    {
        for (int i = 0; i < duties.Length; i++)
        {
            var kit = duties[i];
            if (!kit.Scout || !CanFight(i) || !Active(Units[i]) || kit.Sensor < 0 ||
                books[i].SensorDue != 0 || books[i].RadioDue != 0 || !Enabled(kit.Sensor)) continue;
            if (Detect(i)) books[i].SensorDue = Tick + Profiles[i].Delay;
        }
    }

    private void DeliverScouting()
    {
        for (int i = 0; i < books.Length; ++i)
        {
            ref var log = ref books[i];
            if (log.SensorDue == Tick)
            {
                log.SensorDue = 0;
                int sensor = duties[i].Sensor;
                if (!Active(Units[i]) || !Enabled(sensor)) continue;
                slots[sensor].Received = Tick;
                if (linked[i] && duties[i].Radio >= 0 && Enabled(duties[i].Radio))
                    log.RadioDue = Tick + Profiles[i].Delay;
            }
            if (log.RadioDue != Tick) continue;
            // Already transmitted. A later loss of the sender cannot recall the message.
            log.RadioDue = 0;
            ref var a = ref accounts[Roster[i].Team];
            if (a.LastReport == 0 || Tick - a.LastReport > 240) Events.Add(new(Tick, "recon", i));
            a.LastReport = log.Report = Tick;
            a.Reports++;
        }
    }

    private void Launch(int i)
    {
        ref var log = ref books[i];
        log.Sorties++;
        log.Start = log.Since = Tick;
        log.Duty = bodies[i].Domain == Domain.Air ? Duty.Outbound : Duty.Field;
        if (log.Duty == Duty.Outbound) Events.Add(new(Tick, "sortie", i, Count:log.Sorties));
    }

    // Local dispatch office. The queue holds aircraft physically at this base only.
    // Patrols need no received intelligence. A time-limited radio bulletin opens
    // one launch slot at a time for strike aircraft and rescue flights.
    private void LaunchFlights(int team)
    {
        ref var a = ref accounts[team];
        bool alert = a.LastReport > 0 && Tick - a.LastReport <= 240;
        bool patrol = Tick >= a.Patrol;
        bool combat = alert && Tick >= a.Combat;
        bool supportFlight = alert && Tick >= a.Support;
        if (!patrol && !combat && !supportFlight) return;
        int scout = -1, fighter = -1, transport = -1;
        for (int i = 0; i < books.Length; ++i)
        {
            if (Roster[i].Team != team || bodies[i].Domain != Domain.Air || books[i].Duty != Duty.Standby ||
                !Active(Units[i]) || Units[i].Withdrawal) continue;
            ref readonly var kit = ref duties[i];
            if (Allowance - a.Spent < kit.Rate * (kit.Capacity + 50)) continue;
            if (kit.Scout)
            {
                if (patrol && (scout < 0 || books[i].Sorties < books[scout].Sorties)) scout = i;
                continue;
            }
            if (!linked[i] || kit.Radio < 0 || !Enabled(kit.Radio)) continue;
            if (Profiles[i].Strength > 0)
            {
                if (combat && (fighter < 0 || books[i].Sorties < books[fighter].Sorties)) fighter = i;
            }
            else if (supportFlight && (transport < 0 || books[i].Sorties < books[transport].Sorties)) transport = i;
        }
        if (scout >= 0)
        {
            Launch(scout);
            a.Patrol = Tick + 620;
        }
        else if (fighter >= 0)
        {
            slots[duties[fighter].Radio].Received = Tick;
            Launch(fighter);
            // Costlier flights need longer to fund. Preserve reserves by halving
            // the launch frequency in the second half of the operating budget.
            int seconds = Math.Max(18, (duties[fighter].Rate + 279) / 280);
            a.Combat = Tick + seconds * (a.Spent >= Allowance / 2 ? 20 : 10);
        }
        else if (transport >= 0)
        {
            slots[duties[transport].Radio].Received = Tick;
            Launch(transport);
            a.Support = Tick + (support[team] ? 450 : 900);
        }
    }

    private bool OutOfMissiles(int i)
    {
        if (!duties[i].Missiles || bodies[i].Domain != Domain.Air) return false;
        for (int k = first[i]; k < first[i + 1]; ++k)
            if (slots[k].Remaining > 0 && Enabled(k) && Missile(sockets[k].Part.Family)) return false;
        return true;
    }

    private void Recall(int i)
    {
        ref var u = ref Units[i];
        ref var log = ref books[i];
        log.Duty = Duty.Inbound;
        log.Recalled = log.Since = Tick;
        u.Contact = u.Dispatch = -1;
        log.SensorDue = u.DispatchAt = u.Received = 0;
        mail[i] = default;
        Events.Add(new(Tick, "rtb", i));
    }

    private void Reservice(int i)
    {
        for (int k = first[i]; k < first[i + 1]; ++k)
            if (Enabled(k)) slots[k].Remaining = sockets[k].Total;
        Refit(i, false);
        books[i].Duty = Duty.Standby;
        books[i].Since = Tick;
        Events.Add(new(Tick, "refuel", i));
    }

    private void Homecoming(int i)
    {
        ref var u = ref Units[i];
        u.Mode = Activity.Home;
        u.Returned = u.Crew + u.Passengers;
        Home += u.Returned;
        u.Pose.Speed = 0;
        Events.Add(new(Tick, "home", i, Count:u.Returned));
    }

    private bool PrepareDuty(int i)
    {
        ref var u = ref Units[i];
        ref var l = ref books[i];
        if (!Deployed(i))
        {
            if (u.Withdrawal) { Homecoming(i); return false; }
            if (l.Duty == Duty.Servicing && Tick - l.Since >= 300) Reservice(i);
            if (l.Duty != Duty.Standby || bodies[i].Domain == Domain.Air) return false;
            int delay = duties[i].Scout ? 1 : 120 + (i % 12) * 10;
            if (Tick < delay || accounts[Roster[i].Team].Spent >= Allowance) return false;
            Launch(i);
        }
        if (l.Duty == Duty.Outbound && Tick - l.Start >= 100)
        {
            l.Duty = Duty.Field;
            l.Since = Tick;
        }
        if (l.Duty != Duty.Inbound && u.Task < 0 && u.PendingPickup == 0 &&
            (u.Withdrawal || Remaining(i) == 0 || accounts[Roster[i].Team].Spent >= Allowance ||
             Profiles[i].Ammo > 0 && u.Ammo == 0 || OutOfMissiles(i)))
            Recall(i);
        return true;
    }

    private void Travel(int i, float factor)
    {
        ref var u = ref Units[i];
        ref var l = ref books[i];
        var e = Roster[i];
        // A delayed distress dispatch can divert a returning carrier. Do not expose the
        // rescuee's location before delivery and never mark a pending carrier home.
        bool inbound = l.Duty == Duty.Inbound && u.Task < 0;
        var leg = u.Task >= 0 ? Duty.Field : l.Duty;
        if (inbound)
        {
            u.Mode = Activity.Return;
            u.GoalX = e.X;
            u.GoalZ = e.Z;
        }
        ref readonly var receipt = ref mail[i].Delivered;
        float? observedHeight = u.Mode == Activity.Engage && receipt is { Layer: Domain.Air, Received: > 0 }
            && receipt.Received <= Tick && Tick - receipt.Received <= 35 ? receipt.Marker.Y : null;
        bool landed = Movement.AdvanceV3(ref u.Pose, bodies[i], u.GoalX, u.GoalZ,
            factor, i, Tick, e, duties[i].Scout, leg, Tick - l.Since, observedHeight);
        if (!inbound || u.PendingPickup > 0) return;
        if (bodies[i].Domain == Domain.Air ? !landed :
            Sq(u.Pose.X - e.X) + Sq(u.Pose.Z - e.Z) > Sq(bodies[i].Domain == Domain.Ground ? 8 : 18)) return;
        u.Pose.Speed = 0;
        l.Since = Tick;
        l.Duty = Duty.Servicing;
        u.Mode = Activity.Supply;
        Events.Add(new(Tick, "landed", i));
        if (u.Withdrawal) Homecoming(i);
    }
}
