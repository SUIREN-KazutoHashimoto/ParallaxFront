namespace Parallax.Core.Operations;

/// <summary>Authoritative match. Only the referee, component delivery and projections can see the roster.</summary>
public sealed partial class Operation
{
    public Scenario Scenario { get; }
    public Unit[] Units { get; }
    public Profile[] Profiles { get; }
    public int Tick { get; private set; }
    public Phase Phase { get; private set; }
    public int Hold { get; private set; }
    public int Winner { get; private set; } = -1;
    public int Home { get; private set; }
    public int Alive { get; private set; }
    public int DemolitionTick { get; private set; }
    public List<Incident> Events { get; } = [];
    public IReadOnlyList<Directive> Directives => directives;
    public IReadOnlyDictionary<int,string> Hashes => hashes;
    private readonly List<Directive> directives = [];
    private readonly SortedDictionary<int,string> hashes = [];
    private readonly Body[] bodies;
    private readonly bool[] linked, support = [false, false];
    private readonly int[] damage, next;
    private readonly int[] heads = new int[4 * 64 * 64];
    private int command;
    private readonly bool needsInfantry;
    private Entry[] Roster => Scenario.Roster;
    private static float Sq(float x) => x * x;
    private static float Gap(in Motion a, in Motion b) => Sq(a.X-b.X) + Sq(a.Z-b.Z);
    private static bool Active(in Unit u) => u.Hp > 0 && u.Mode != Activity.Home;

    public Operation(Scenario scenario)
    {
        Formation.Validate(scenario);
        Scenario = scenario;
        needsInfantry = Roster.Any(e => e.Team == 0 && e.Kind == Kind.Infantry);
        int count = Roster.Length;
        bodies = new Body[count]; linked = new bool[count];
        damage = new int[count]; next = new int[count];
        Units = new Unit[count]; Profiles = new Profile[count];
        int[] serial = new int[2];
        for (int i = 0; i < count; ++i)
        {
            var e = Roster[i];
            Body b = bodies[i] = Catalog.Bodies[(int)e.Kind];
            var p = Profiles[i] = Catalog.Evaluate(e.Kind, e.Gear);
            linked[i] = e.Gear.Any(m => Catalog.Get(m.Part).Family == "radio");
            var (x,z) = Briefing(e, b.Domain, serial[e.Team]++);
            Units[i] = new()
            {
                Pose = Movement.Initialize(b, e.X, e.Z, e.Team == 0 ? 0 : MathF.PI, i),
                Hp = 100, Crew = b.Crew, Ammo = p.Ammo, Medicine = p.Medicine, Reserve = p.Reserve,
                Carrier = -1, Contact = -1, Other = -1, Source = -1, Dispatch = -1, Task = -1,
                DestinationX = x, DestinationZ = z, GoalX = x, GoalZ = z
            };
            if (e.Team == 0) Alive += b.Crew;
        }
        if (v2) { FitComponents(); reports = new Report[count]; PostReports(); }
        if (v3) OpenBases();
        Checkpoint();
    }

    // The public briefing is prepared once. No other positions are consulted to create the waypoints.
    private static (float X, float Z) Briefing(Entry e, Domain layer, int serial)
    {
        int dir = e.Team == 0 ? -1 : 1;
        if (layer is Domain.Sea or Domain.Sub)
            return (2048 + dir * (22 + serial % 3 * 24), Math.Clamp(e.Z + (serial / 6 % 3 - 1) * 33, 2590, 4050));
        if (layer == Domain.Air)
            return (2048 + dir * (serial % 7 * 22), 1940 + serial % 13 * 21);
        if (e.Kind != Kind.Infantry)
            return (2048 + dir * (20 + serial / 16 % 6 * 10), 1898 + serial % 16 * 20);
        float extent = e.Team == 0 ? 1 : 1.33f;
        return (2048 + dir * (6 + serial / 50 % 21 * 4) * extent,
            2048 + ((serial % 50) - 24.5f) * 4 * extent);
    }

    public void Step()
    {
        if (Winner >= 0) return;
        ++Tick;
        while (command < directives.Count && directives[command].Tick == Tick)
        {
            var d = directives[command++];
            support[d.Team] = d.Support;
            Events.Add(new(Tick, d.Support ? "assist" : "normal", -1, d.Team));
        }
        if (v3)
        {
            DeliverScouting();
            if (Tick % 10 == 1)
            {
                LaunchFlights(0);
                LaunchFlights(1);
            }
        }
        Move();
        if (v2)
        {
            SettleMotion();
            Partition();
            if (Tick % 10 == 0)
            {
                ObserveObjects();
                if (v3) { SampleScouts(); Bill(); }
                Service();
            }
            AdvanceObjects();
        }
        else if (Tick % 10 == 0)
        {
            Partition();
            Observe();
            Service();
        }
        if (v2) ApplyDamage(); else Resolve();
        if (Tick % 5 == 0) DispatchRescue();
        if (v2) PostReports();
        Evaluate();
        if (Tick % 300 == 0 || Winner >= 0) Checkpoint();
    }

    private void Move()
    {
        for (int i = 0; i < Units.Length; i++)
        {
            ref var u = ref Units[i];
            Body body = bodies[i];
            if (!Active(u))
            {
                if (u.Hp <= 0 && body.Domain == Domain.Air && u.Pose.Y > 0)
                {
                    u.Pose.Y = Math.Max(0, u.Pose.Y - 1 - .05f * (Tick-u.DisabledAt));
                    u.Pose.Bank += .035f; u.Pose.Pitch = Math.Max(-.45f, u.Pose.Pitch - .02f);
                    if (u.Pose.Y == 0) Events.Add(new(Tick, "wreck", i));
                }
                continue;
            }
            var e = Roster[i];
            ref readonly var p = ref Profiles[i];
            if (u.DispatchAt != 0 && Tick >= u.DispatchAt)
            {
                if (v2) Deliver(i);
                u.Contact = u.Dispatch; u.Notice = u.ReportedAt; u.Received = Tick;
                u.DispatchAt = 0; u.Dispatch = -1;
            }
            if (Tick - u.Received > 35) u.Contact = -1;
            // The public objective beacon also posts a slow bulletin to isolated mission receivers.
            if (e.Team == 0 && !u.Withdrawal && DemolitionTick > 0 && Tick >= DemolitionTick + (linked[i] ? p.Delay : 120))
            {
                u.Withdrawal = true;
                u.OrderTick = Tick;
                Events.Add(new(Tick,"withdraw",i));
            }
            if (v3 && !PrepareDuty(i)) continue;
            if (u.PendingPickup > 0 && Tick >= u.DeliveryTick)
            {
                u.Task = u.PendingPickup - 1;
                u.GoalX = u.PickupX; u.GoalZ = u.PickupZ;
                u.PendingPickup = 0;
            }
            if (u.Task >= 0 && Receive(i, u.Task)) u.Task = -1;
            u.Mode = LocalDecision.Select(new(u.Task >= 0, u.Withdrawal, u.Contact >= 0, u.Received,
                u.Ammo, u.Reserve, p.Strength), Tick);
            if (u.Task < 0)
            {
                u.GoalX = u.Withdrawal ? e.X : u.DestinationX;
                u.GoalZ = u.Withdrawal ? e.Z : u.DestinationZ;
            }
            float factor = (.72f + u.Hp * .0028f) * (1 - .09f * p.Weight / p.Capacity);
            if (v3) { Travel(i, factor); continue; }
            Movement.Advance(ref u.Pose, body, u.GoalX, u.GoalZ, factor, i, Tick);
            if (!u.Withdrawal || u.Task >= 0 || u.PendingPickup > 0) continue;
            float radius = body.Domain switch
            {
                Domain.Air when body.Kind is Kind.Tilt or Kind.Helicopter => 25,
                Domain.Air => 160, Domain.Ground => 8, _ => 15
            };
            var home = Movement.Waypoint(body, e.X, e.Z);
            if (Sq(u.Pose.X-home.X) + Sq(u.Pose.Z-home.Z) > Sq(radius))
                continue;
            Homecoming(i);
        }
    }

    private void Evaluate()
    {
        if (DemolitionTick == 0)
        {
            int a = 0, b = 0, occupying = 0;
            for (int i = 0; i < Units.Length; i++)
            {
                ref readonly Unit u = ref Units[i];
                if (!Active(u) || bodies[i].Domain != Domain.Ground || Relief(i) ||
                    Sq(u.Pose.X-2048) + Sq(u.Pose.Z-2048) > 14400) continue;
                if (Roster[i].Team == 0)
                {
                    ++a;
                    if (bodies[i].Kind == Kind.Infantry) ++occupying;
                }
                else ++b;
            }
            if (a+b > 0) Phase = Phase.Contest;
            if (a > b && (occupying > 0 || !needsInfantry))
            {
                if (++Hold == 1) Events.Add(new(Tick, "hold", -1));
                if (Hold >= Scenario.HoldSeconds * 10)
                {
                    DemolitionTick = Tick;
                    Phase = Phase.Return;
                    Events.Add(new(Tick, "demolish", -1));
                }
            }
            else if (Hold != 0)
            {
                Hold = 0;
                Events.Add(new(Tick, "reset", -1));
            }
        }
        if (Alive == 0) Winner = 1;
        else if (DemolitionTick > 0 && Home == Alive) Winner = 0;
        else if (Tick >= Scenario.Seconds * 10) Winner = 1;
        if (Winner >= 0)
        {
            Phase = Phase.End;
            Events.Add(new(Tick, "end", -1, Winner));
        }
    }
}

/// <summary>Decision input is value-only. No world, roster, pending messages or query service.</summary>
public readonly record struct LocalReport(bool Pickup, bool Withdrawal, bool Contact, int Received,
    int Ammo, int Reserve, int Strength);

public static class LocalDecision
{
    public static Activity Select(in LocalReport self, int tick) =>
        self.Pickup ? Activity.Rescue : self.Withdrawal ? Activity.Return :
        self.Contact && self.Received <= tick && tick - self.Received <= 35 &&
        self.Ammo > 0 && self.Strength > 0 ? Activity.Engage :
        self.Reserve > 0 ? Activity.Supply : Activity.Move;
}
