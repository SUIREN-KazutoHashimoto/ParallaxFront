namespace Parallax.Core.Operations;

public static partial class Catalog
{
    // Individual load slots draw from a common stock per resource. The first slot is spent first
    // and restored last. Reconstruct on demand from the projection; no per-frame inventory copies.
    public static Dictionary<string,(int Remaining, int Total)> Stock(VisibleUnit unit)
    {
        Dictionary<string,(int Remaining, int Total)> slots = new(StringComparer.Ordinal);
        if (unit.Components.Length > 0)
        {
            foreach (var slot in unit.Components)
                if (slot.Total > 0) slots.Add(slot.MountId, (slot.Remaining, slot.Total));
            return slots;
        }
        int ammo = unit.State.Ammo, aid = unit.State.Medicine, reserve = unit.State.Reserve;
        void Allocate(Mount m, Part p, ref int pool)
        {
            int total = m.Count * p.Capacity;
            int amount = Math.Min(total, pool);
            slots.Add(m.Id,(amount,total));
            pool -= amount;
        }
        void Visit(Mount[] mounts)
        {
            for (int i=mounts.Length-1; i>=0; --i)
            {
                var m = mounts[i];
                Visit(m.Children);
                var part = Get(m.Part);
                switch (Spec(part.Family).Effect)
                {
                    case Effect.Action or Effect.Ammo: Allocate(m,part,ref ammo); break;
                    case Effect.Aid: Allocate(m,part,ref aid); break;
                    case Effect.Supply: Allocate(m,part,ref reserve); break;
                }
            }
        }
        Visit(unit.Entry.Gear);
        return slots;
    }
}
