namespace Parallax.Core.Operations;

public sealed partial class Operation
{
    private bool v2 => Scenario.Ruleset is "operation-v2" or "operation-v3";
    private bool v3 => Scenario.Ruleset == "operation-v3";
    private enum Resource { None, Special, Magazine, Ammo, Aid, Reserve }
    private readonly record struct Socket(string Id, Part Part, int Parent, Resource Pool, int Total);
    private struct Slot
    {
        public int Remaining, Received, Broken;
    }
    private int[] first = [];
    private Socket[] sockets = [];
    private Slot[] slots = [];
    private bool[] reliefAtStart = [];
    private readonly List<PlannerEntry> plans = [];
    public IReadOnlyList<PlannerEntry> Plans => plans;
    public void RecordPlan(PlannerEntry entry)
    {
        if (!v2 || entry.Tick < 0 || entry.Tick > Tick || entry.Team is < 0 or > 1)
            throw new ArgumentException("Invalid plan time or side.");
        plans.RemoveAll(p => p.Tick > Tick);
        plans.Add(entry);
    }

    private static bool Missile(string family) => family is "aam" or "agm" or "asm" or "sam" or "ssm";
    private static bool Thrown(string family) => family is "smoke" or "grenade" or "flare" or "launcher";
    private static Resource Pool(string family) => family switch
    {
        "mine" or "rocket" => Resource.Special,
        _ when Missile(family) || Thrown(family) => Resource.Special,
        "ammo" or "shell" => Resource.Ammo,
        "repair" or "supply" or "recovery" => Resource.Reserve,
        "medical" or "rescue" => Resource.Aid,
        "pistol" or "rifle" or "smg" or "precision" or "light" or "heavy" or "vehicle" or
            "cannon" or "main" or "airgun" or "naval" or "torpedo" => Resource.Magazine,
        _ => Resource.None
    };

    private static void Attach(List<Socket> layout, Mount m, int parent)
    {
        int id = layout.Count;
        var part = Catalog.Get(m.Part);
        Resource r = Pool(part.Family);
        int total = r switch { Resource.None => 0, Resource.Special => m.Count, _ => m.Count * part.Capacity };
        layout.Add(new(m.Id, part, parent, r, total));
        foreach (var child in m.Children) Attach(layout, child, id);
    }

    public static Profile EvaluateV2(Kind kind, Mount[] gear)
    {
        Profile profile = Catalog.Evaluate(kind, gear);
        List<Socket> layout = [];
        foreach (var m in gear) Attach(layout, m, -1);
        var tally = new Inventory();
        foreach (var s in layout)
            tally.Add(s, s.Total, s.Parent >= 0 && Missile(layout[s.Parent].Part.Family));
        return tally.Update(profile, true);
    }

    private void FitComponents()
    {
        first = new int[Units.Length + 1];
        mail = new Mail[Units.Length];
        List<Socket> layout = [];
        for (int i = 0; i < Units.Length; i++)
        {
            foreach (var m in Roster[i].Gear) Attach(layout, m, -1);
            first[i+1] = layout.Count;
        }
        sockets = layout.ToArray();
        slots = sockets.Select(s => new Slot { Remaining = s.Total }).ToArray();
        for (int i = 0; i < Units.Length; ++i) Refit(i, true);
        reliefAtStart = Profiles.Select(p => p.Strength == 0 && p.Seats > 0).ToArray();
    }

    private bool Enabled(int key)
    {
        for (int k = key; k >= 0; k = sockets[k].Parent)
            if (slots[k].Broken != 0 || (k != key && sockets[k].Pool == Resource.Special && slots[k].Remaining == 0))
                return false;
        return true;
    }

    private struct Inventory
    {
        public int Ammo, Aid, Reserve;
        public bool Linked;
        private int maximum, strength, armor, signal;

        public void Add(in Socket s, int remaining, bool payload)
        {
            var part = s.Part;
            switch (s.Pool)
            {
                case Resource.Special:
                case Resource.Magazine:
                    strength = Math.Max(strength, Math.Max(1, part.Power));
                    goto case Resource.Ammo;
                case Resource.Ammo: Ammo += remaining; maximum += s.Total; break;
                case Resource.Aid: Aid += remaining; break;
                case Resource.Reserve: Reserve += remaining; break;
            }
            if (payload) return;
            if (part.Family == "radio") Linked = true;
            if (part.Family is "radio" or "relay" or "optics" or "night" or "radar" or "sonar" or "map" or "memory")
                signal += part.Power + part.Capacity;
            if (part.Family is "armor" or "vest" or "fire") armor += part.Power + part.Capacity / 2;
        }

        public readonly Profile Update(Profile basis, bool initial) => basis with
        {
            Ammo = maximum, Strength = strength, Armor = Math.Min(20,armor), Delay = Math.Max(2,16-signal/2),
            Medicine = initial ? Aid : basis.Medicine, Reserve = initial ? Reserve : basis.Reserve
        };
    }

    private void Refit(int i, bool initial)
    {
        var tally = new Inventory();
        for (int k = first[i]; k < first[i + 1]; k++)
        {
            if (!Enabled(k)) continue;
            ref readonly var s = ref sockets[k];
            tally.Add(s, slots[k].Remaining, s.Parent >= 0 && Missile(sockets[s.Parent].Part.Family));
        }
        Profiles[i] = tally.Update(Profiles[i], initial);
        linked[i] = tally.Linked;
        Units[i].Ammo = tally.Ammo; Units[i].Medicine = tally.Aid; Units[i].Reserve = tally.Reserve;
    }

    private void DamageComponent(int i)
    {
        int n = first[i+1] - first[i];
        for (int m = 0; m < n; ++m)
        {
            int k = first[i] + (Tick + i + Units[i].Hits + m) % n;
            if (!Enabled(k) || (sockets[k].Total > 0 && slots[k].Remaining == 0)) continue;
            slots[k].Broken = 1;
            Refit(i, false);
            Events.Add(new(Tick, "damage", i, Count:k-first[i]));
            break;
        }
    }

    private int SpendResource(int i, Resource resource, int amount)
    {
        int n = amount;
        for (int k = first[i]; n > 0 && k < first[i+1]; k++)
        {
            if (sockets[k].Pool != resource || !Enabled(k)) continue;
            int take = Math.Min(n, slots[k].Remaining);
            slots[k].Remaining -= take;
            n -= take;
        }
        return amount - n;
    }

    // Special objects are single-use, never re-created by a generic ammunition refill.
    private int Resupply(int i, int amount)
    {
        int n = amount;
        for (int k = first[i+1]-1; n > 0 && k >= first[i]; --k)
        {
            if (sockets[k].Pool is not (Resource.Ammo or Resource.Magazine) || !Enabled(k)) continue;
            int add = Math.Min(n, sockets[k].Total - slots[k].Remaining);
            slots[k].Remaining += add;
            n -= add;
        }
        return amount-n;
    }

    private ComponentState[] ComponentsFor(int i)
    {
        var result = new ComponentState[first[i+1]-first[i]];
        for (int k = first[i]; k < first[i+1]; ++k)
        {
            ref readonly var s = ref slots[k];
            bool detached = sockets[k].Parent >= 0 && sockets[sockets[k].Parent].Pool == Resource.Special
                && slots[sockets[k].Parent].Remaining == 0;
            result[k-first[i]] = new(sockets[k].Id, s.Remaining, sockets[k].Total,
                !Enabled(k) && !detached, s.Received);
        }
        return result;
    }

    // A decision receives only this unit's loadout segment and a receipt. It cannot query the arena.
    private static int SelectMount(ReadOnlySpan<Socket> equipment, ReadOnlySpan<Slot> stock,
        int start, Domain own, in Receipt note, int rounds, float gapSquared)
    {
        int ordinary = -1, special = -1;
        for (int j = 0; j < equipment.Length; j++)
        {
            ref readonly var mount = ref equipment[j];
            if (mount.Pool is not (Resource.Magazine or Resource.Special)) continue;
            if (stock[j].Broken != 0) continue;
            bool broken = false;
            for (int p = mount.Parent; p >= 0; p = equipment[p-start].Parent)
                if (stock[p-start].Broken != 0) broken = true;
            if (broken) continue;
            if (mount.Pool == Resource.Magazine)
            {
                if (note.Layer == own && (stock[j].Remaining > 0 || rounds > 0) &&
                    (ordinary < 0 || mount.Part.Power > equipment[ordinary].Part.Power)) ordinary = j;
                continue;
            }
            if (stock[j].Remaining == 0) continue;
            var family = mount.Part.Family;
            bool allowed = family switch
            {
                "asm" => note.Layer == Domain.Sea, "aam" or "sam" => note.Layer == Domain.Air,
                "ssm" or "agm" => note.Layer == Domain.Ground,
                _ => note.Layer == own && own == Domain.Ground
            };
            if (!allowed) continue;
            if (family is "grenade" or "flare" or "smoke" && gapSquared > 52 * 52) continue;
            if (family is "mine" or "smoke" or "flare" or "rocket" or "launcher") return start + j;
            special = j;
        }
        return special >= 0 ? special + start : ordinary >= 0 ? ordinary + start : -1;
    }
}
