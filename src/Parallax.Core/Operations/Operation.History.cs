using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Parallax.Core.Operations;

public sealed partial class Operation
{
    private record Snapshot(Unit[] State, int Tick, int Home, int Alive, Phase Phase, int Hold,
        int Demolition, int Winner, int Inputs, bool A, bool B, int Count, ObjectSnapshot? Scene, Logbook[] Books, Account[] Accounts);
    private sealed record ObjectSnapshot(int Serial, int History, Slot[] Gear, Mail[] Mailboxes, Flight[] Live,
        int[] Smoke, Report[] Reports);
    private readonly List<Snapshot> checkpoints = [];

    private void Checkpoint()
    {
        hashes[Tick] = Digest();
        checkpoints.Add(new((Unit[])Units.Clone(), Tick, Home, Alive, Phase, Hold,
            DemolitionTick, Winner, command, support[0], support[1], Events.Count,
            !v2 ? null : new(serial, objectHistory.Count, (Slot[])slots.Clone(), (Mail[])mail.Clone(),
                flights.ToArray(), haze.ToArray(), (Report[])reports.Clone()),
            (Logbook[])books.Clone(), (Account[])accounts.Clone()));
    }

    public void SetPolicy(int team, bool assist)
    {
        if (team is < 0 or > 1 || Winner >= 0) throw new ArgumentException("Invalid team or match already ended.");
        plans.RemoveAll(x => x.Tick > Tick);
        directives.RemoveAll(x => x.Tick > Tick + 1);
        directives.Add(new(Tick + 1, team, assist));
    }

    public void RunTo(int tick)
    {
        if (tick < Tick) throw new ArgumentException("Use Seek for earlier ticks.");
        while (Tick < tick && Winner < 0) Step();
    }

    public void Seek(int tick)
    {
        if (tick < 0 || tick > Scenario.Seconds * 10) throw new ArgumentException("Tick outside match.");
        if (tick < Tick)
        {
            var p = checkpoints.Last(x => x.Tick <= tick);
            checkpoints.RemoveAll(x => x.Tick > tick);
            foreach (int t in hashes.Keys.Where(t => t > tick).ToArray()) hashes.Remove(t);
            p.State.CopyTo(Units, 0);
            p.Books.CopyTo(books, 0);
            p.Accounts.CopyTo(accounts, 0);
            if (p.Scene is { } scene)
            {
                serial = scene.Serial;
                objectHistory.RemoveRange(scene.History, objectHistory.Count-scene.History);
                scene.Gear.CopyTo(slots,0);
                scene.Mailboxes.CopyTo(mail,0);
                scene.Reports.CopyTo(reports,0);
                flights.Clear(); flights.AddRange(scene.Live);
                haze.Clear(); haze.UnionWith(scene.Smoke);
                for (int i = 0; i < Units.Length; ++i) Refit(i,false);
            }
            (Tick, Home, Alive, Phase, Hold, DemolitionTick, Winner, command) =
                (p.Tick,p.Home,p.Alive,p.Phase,p.Hold,p.Demolition,p.Winner,p.Inputs);
            support[0] = p.A; support[1] = p.B;
            Events.RemoveRange(p.Count, Events.Count-p.Count);
        }
        RunTo(tick);
    }

    public Operation Fork()
    {
        var copy = new Operation(Scenario);
        copy.directives.AddRange(directives.Where(d => d.Tick <= Tick));
        copy.RunTo(Tick);
        copy.plans.AddRange(plans.Where(e => e.Purpose == "placement" || e.Tick < Tick));
        return copy;
    }

    // All fields in the canonical state are 32-bit primitives without padding; little-endian x64.
    public string Digest()
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<int> header = stackalloc int[] { Tick, Home, Alive, (int)Phase, Hold, DemolitionTick, Winner,
            support[0] ? 1 : 0, support[1] ? 1 : 0, command };
        sha.AppendData(MemoryMarshal.AsBytes(header));
        sha.AppendData(MemoryMarshal.AsBytes(Units.AsSpan()));
        if (v2)
        {
            sha.AppendData("operation-v2"u8);
            sha.AppendData(MemoryMarshal.AsBytes(slots.AsSpan()));
            sha.AppendData(MemoryMarshal.AsBytes(mail.AsSpan()));
            sha.AppendData(MemoryMarshal.AsBytes(reports.AsSpan()));
            sha.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(flights)));
            Span<int> objects = stackalloc int[] { serial, objectHistory.Count, flights.Count, haze.Count };
            sha.AppendData(MemoryMarshal.AsBytes(objects));
            sha.AppendData(MemoryMarshal.AsBytes(haze.Order().ToArray().AsSpan()));
        }
        if (v3)
        {
            sha.AppendData("operation-v3"u8);
            sha.AppendData(MemoryMarshal.AsBytes(books.AsSpan()));
            sha.AppendData(MemoryMarshal.AsBytes(accounts.AsSpan()));
        }
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    public OpView View(int team = -1, int individual = -1)
    {
        if (team is < -1 or > 1 || individual < -1 || individual >= Units.Length ||
            (team >= 0 && individual >= 0 && Roster[individual].Team != team))
            throw new ArgumentException("Invalid perspective.");
        bool Include(int i) => i >= 0 && (individual < 0 || individual == i) && (team < 0 || Roster[i].Team == team);
        bool limited = team != -1 || individual != -1;
        List<VisibleUnit> visible = new(individual >= 0 ? 1 : team < 0 ? Units.Length : Units.Length / 2);
        for (int i = 0; i < Units.Length; i++)
        {
            if (!Include(i)) continue;
            var u = Units[i];
            if (limited)
            {
                u.PendingPickup = u.DeliveryTick = 0; u.PickupX = u.PickupZ = 0;
                u.Dispatch = -1; u.DispatchAt = 0; u.ReportedAt = 0;
                if (!Include(u.Contact)) u.Contact = -1;
                if (!Include(u.Other)) u.Other = -1;
                if (!Include(u.Carrier) && u.Carrier >= 0) u.Carrier = -2;
                if (!Include(u.Source)) u.Source = -1;
                if (!Include(u.Task)) u.Task = -1;
            }
            visible.Add(new(i, Roster[i], u) { Service = v3 ? Status(i) : default, Components = v2 ? ComponentsFor(i) : [] });
        }
        List<Incident> recent = [];
        for (int i = Events.Count - 1; i >= 0 && Events[i].Tick > Tick - 30; i--)
        {
            var e = Events[i];
            if (!limited || (e.Actor < 0 && e.Kind is "end" or "demolish" or "hold" or "reset") ||
                (Include(e.Actor) && (e.Other < 0 || Include(e.Other)))) recent.Add(e);
        }
        recent.Reverse();
        bool showCounts = individual < 0 && team != 1;
        return new(Tick,Phase,Hold,Winner,showCounts ? Home : -1,showCounts ? Alive : -1,
            visible.ToArray(), recent.ToArray())
        {
            V3 = v3, Bases = v3 ? Formation.Bases() : [],
            Teams = !v3 || individual >= 0 ? [] : team < 0 ? [Costs(0), Costs(1)] : [Costs(team)],
            V2 = v2, Demolished = DemolitionTick > 0,
            Objects = !v2 || limited ? [] : flights.Select(f => Project(f)).ToArray(),
            ObjectEvents = !v2 ? [] : objectHistory.AsEnumerable().Reverse().TakeWhile(e => e.Tick > Tick - 30)
                .Where(e => !limited || (Include(e.Actor) && e.Kind is "plant" or "throw" or "launch" or "shoot"))
                .Select(e => limited ? e with { ObjectId = -1 } : e).Reverse().ToArray()
        };
    }
}
