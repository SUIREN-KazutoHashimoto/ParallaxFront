using System.Collections.Immutable;

namespace Parallax.Core.Fields;

/// <summary>Only the owner and its children are encoded. No references, scripts, global services or world handles.</summary>
public sealed record GearNode(string Part, ImmutableArray<GearNode> Children)
{
    public GearNode? At(string slot)
    {
        foreach (var child in Children)
            if (FieldGear.Spec(child.Part).Slot == slot) return child;
        return null;
    }
}

public sealed record GearPart(string Id, string Slot, int Price, ImmutableArray<string> Sockets);

/// <summary>Closed, content-addressable vocabulary for the public assignment game.</summary>
public static class FieldGear
{
    public const int StandardBudget = 900;
    public const int LegacyBudget = 100_000;
    public const int MaxBudget = 1_000_000;
    public static ImmutableArray<GearPart> Parts { get; } =
    [
        new("rig", "root", 0, ["link", "map", "trim", "arena", "pack"]),
        new("radio", "link", 6, ["channel"]),
        new("courier", "link", 2, ["channel"]),
        new("all", "channel", 5, []),
        new("regular", "channel", 2, []),
        new("bonus", "channel", 3, []),
        new("chart", "map", 4, []),
        new("stripe", "trim", 1, []),
        new("pennant", "trim", 3, ["badge"]),
        new("sun", "badge", 2, []),
        new("wave", "badge", 2, []),
        .. ArenaGear.Parts,
        .. CargoGear.Parts
    ];
    private static readonly Dictionary<string,GearPart> Index = Parts.ToDictionary(p => p.Id, StringComparer.Ordinal);
    public static GearPart Spec(string part) => Index[part];
    public static GearNode Default { get; } = new("rig", [new("radio", [new("all", [])]), new("chart", [])]);
    public static GearNode Loadout(FieldUnit unit) => unit.Equipment ?? Default;
    public static int Budget(FieldTeam team) => team.Budget ?? LegacyBudget;

    // The slot graph is acyclic. No valid tree can be deeper than rig / arena / deck / charm.
    public static bool Valid(GearNode? node, string slot = "root")
    {
        if (node?.Part == null || !Index.TryGetValue(node.Part, out var spec) ||
            spec.Slot != slot || node.Children.IsDefault || node.Children.Length > spec.Sockets.Length) return false;
        int mask = 0;
        foreach (var child in node.Children)
        {
            if (child?.Part == null || !Index.TryGetValue(child.Part, out var part)) return false;
            int index = spec.Sockets.IndexOf(part.Slot);
            if (index < 0 || (mask & 1 << index) != 0 || !Valid(child, part.Slot)) return false;
            mask |= 1 << index;
        }
        return true;
    }

    /// <summary>Replace a subtree by slot. Empty ancestors cannot receive children. The input is never mutated.</summary>
    public static GearNode Replace(GearNode root, string path, GearNode? replacement)
    {
        var steps = path.Split('/');
        GearNode Visit(GearNode node, int depth)
        {
            string slot = steps[depth];
            var sockets = Spec(node.Part).Sockets;
            if (!sockets.Contains(slot)) throw new ArgumentException("Missing socket.", nameof(path));
            var current = node.At(slot);
            var next = depth == steps.Length - 1 ? replacement
                : Visit(current ?? throw new ArgumentException("Empty socket.", nameof(path)), depth + 1);
            if (next != null && !Valid(next, slot)) throw new ArgumentException("Incompatible subtree.", nameof(replacement));
            if (current == next) return node;
            var children = node.Children.Where(c => c != current);
            if (next != null) children = children.Append(next);
            return node with { Children = [.. children.OrderBy(c => sockets.IndexOf(Spec(c.Part).Slot))] };
        }
        if (!Valid(root)) throw new ArgumentException("Invalid equipment.", nameof(root));
        return Visit(root, 0);
    }

    // Keep compatible children when swapping parents. Detaching removes the entire subtree.
    public static GearNode Swap(GearNode root, string path, string part)
    {
        if (!Valid(root)) throw new ArgumentException("Invalid equipment.", nameof(root));
        if (part == "none") return Replace(root, path, null);
        if (!Index.TryGetValue(part, out var next)) throw new ArgumentException("Unknown part.", nameof(part));
        GearNode? existing = root;
        foreach (string slot in path.Split('/')) existing = existing?.At(slot);
        var replacement = new GearNode(part, existing == null ? [] :
            [.. existing.Children.Where(c => next.Sockets.Contains(Spec(c.Part).Slot))]);
        return Replace(root, path, replacement);
    }

    public static int Cost(GearNode node) => Spec(node.Part).Price + node.Children.Sum(Cost);
    public static int BaseCost(string shape) => shape switch
    {
        "infantry" => 20, "tank" => 120, "carrier" => 75, "jet" => 155, "ship" => 180,
        "truck" => 30, "vtol" => 65, "boat" => 45, "sub" => 50,
        _ => throw new ArgumentOutOfRangeException(nameof(shape))
    };
    public static int Cost(FieldUnit unit, UnitType type) => BaseCost(type.ShapeId) + Cost(Loadout(unit));
    public static int Spent(FieldScenario scenario, string team)
    {
        // Drafts can contain a dangling type until the editor has reported the corresponding issue.
        var types = scenario.UnitCatalog.ToDictionary(t => t.Id, StringComparer.Ordinal);
        return scenario.Roster.Where(u => u.Team == team && types.ContainsKey(u.Type)).Sum(u => Cost(u, types[u.Type]));
    }

    public static bool HasChart(FieldUnit unit) => Loadout(unit).At("map") != null;
    // Only pre-published game notices can enter. Open and closed share exactly the same route.
    public static int? DeliveryDelay(FieldUnit unit, string kind)
    {
        if (kind is not ("collect" or "bonus")) return null;
        var link = Loadout(unit).At("link");
        if (link?.At("channel") is not { } channel) return null;
        if (channel.Part != "all" && channel.Part != (kind == "collect" ? "regular" : "bonus")) return null;
        return unit.DelayTicks + (link.Part == "courier" ? 12 : 0);
    }
}
