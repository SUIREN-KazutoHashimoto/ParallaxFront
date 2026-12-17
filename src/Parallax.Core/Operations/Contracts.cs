namespace Parallax.Core.Operations;

// Operation-v1. All simulation lengths are metres. X east, Z south, height Y.
// Unit indices are stable for the match. A person aboard a vehicle belongs to its crew manifest.
public enum Kind { Infantry, LightTank, Tank, HeavyTank, Four, Six, Eight, Truck, Transport, Recovery,
    Jet, Twin, Delta, Sweep, Cargo, Helicopter, Tilt, Warship, Boat, Support, Sub }
public enum Domain { Ground, Air, Sea, Sub }
public enum Phase { Advance, Contest, Return, End }
public enum Activity { Move, Engage, Rescue, Supply, Home, Disabled, Lost, Return }
public record Body(Kind Kind, string Name, Domain Domain, int Price, int Crew, int Seats, int Capacity, float Speed);
public record Part(string Id, string Name, string Family, int Price, int Weight, int Power, int Capacity);
public record Mount(string Id, string Part, int Count, Mount[] Children);
public record Entry(string Id, int Team, Kind Kind, float X, float Z, Mount[] Gear);
public record Scenario(Entry[] Roster, int Budget = 250000, int Seconds = 900, int HoldSeconds = 30,
    int Seed = 42, string Ruleset = "operation-v1", int Size = 4096);
public readonly record struct Profile(int Cost, int Weight, int Strength, int Armor, int Delay, int Ammo,
    int Medicine, int Reserve, int Seats, int Capacity);
public struct Motion
{
    public float X, Y, Z, Speed, Yaw, Bank, Pitch, Distance;
    // angles in radians. Forward is (cos(yaw), 0, sin(yaw)).
}
public struct Unit
{
    public Motion Pose;
    public Activity Mode;
    public int Hp, Ammo, Medicine, Reserve, Crew, Passengers, Returned, Dead, Hits;
    public int Notice, Received, Contact, LastShot, LastHit, Other, Carrier;
    public float GoalX, GoalZ;
    private int withdrawal;
    public bool Withdrawal { readonly get => withdrawal != 0; set => withdrawal = value ? 1 : 0; }
    public int Dispatch, DispatchAt, Task, Source, DisabledAt, OrderTick, ReportedAt;
    public float DestinationX, DestinationZ;
    internal int PendingPickup, DeliveryTick;
    internal float PickupX, PickupZ;
}
public record Incident(int Tick, string Kind, int Actor, int Other = -1, int Count = 0);
public readonly record struct VisibleUnit(int Index, Entry Entry, Unit State);
public record OpView(int Tick, Phase Phase, int Hold, int Winner, int Home, int Alive, VisibleUnit[] Units, Incident[] Events)
{
    public bool Demolished { get; init; }
}
public record Directive(int Tick, int Team, bool Support);
