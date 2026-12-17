using System.Collections.Immutable;
using Parallax.Core.Fields;

namespace Parallax.App.Fields;

/// <summary>One editing session. A command holds the immutable states on either side of a change.</summary>
public sealed class FieldEditor
{
    private const int HistoryLimit = 128;
    private sealed record Edit(string Label, FieldScenario Before, FieldScenario After);
    private readonly List<Edit> history = new(HistoryLimit);
    private int cursor;

    public FieldScenario Draft { get; private set; }
    public IReadOnlyList<FieldIssue> Issues { get; private set; }
    public bool CanPlay => Issues.Count == 0;
    public bool CanUndo => cursor > 0;
    public bool CanRedo => cursor < history.Count;
    public long Revision { get; private set; }

    public FieldEditor(FieldScenario initial)
    {
        // Inspect runs ValidateShape first. Incomplete placement is editable, invalid structure is not.
        Issues = FieldValidator.Inspect(initial);
        Draft = initial;
    }

    public void Apply(string label, FieldScenario draft)
    {
        if (Draft == draft) return;
        var issues = FieldValidator.Inspect(draft);
        // Validate before dropping redo or evicting the oldest command.
        history.RemoveRange(cursor, history.Count - cursor);
        if (history.Count == HistoryLimit) history.RemoveAt(0);
        history.Add(new(label, Draft, draft));
        Publish(draft, issues, history.Count);
    }

    public void Undo()
    {
        if (!CanUndo) return;
        var previous = history[cursor - 1].Before;
        Publish(previous, FieldValidator.Inspect(previous), cursor - 1);
    }

    public void Redo()
    {
        if (!CanRedo) return;
        var next = history[cursor].After;
        Publish(next, FieldValidator.Inspect(next), cursor + 1);
    }

    private void Publish(FieldScenario draft, IReadOnlyList<FieldIssue> issues, int index)
    {
        Draft = draft;
        Issues = issues;
        cursor = index;
        Revision++; // Undo and redo also invalidate in-flight placement requests.
    }

    public void WaterLevel(int seaLevel)
    {
        var map = Draft.Map;
        if (map.SeaLevel == seaLevel) return;
        var updated = map with { SeaLevel = seaLevel, Land = [.. map.Heights.Select(h => h > seaLevel)] };
        Apply("水位", Draft with { Map = updated });
    }

    /// <summary>One drag, one command. Clip the disk at the edge and affect each cell once per drag.</summary>
    public void Paint(string brush, IEnumerable<(int X, int Z)> cells, int value = 1, int radius = 0)
    {
        var map = Draft.Map;
        var regions = Draft.Regions;
        if (radius < 0) throw new ValidationError("RADIUS", "ブラシの半径は0以上にしてください。");
        if (brush is "raise" or "lower" or "water" && value < 0)
            throw new ValidationError("TERRAIN", "増減量と水深は0以上にしてください。");
        if (brush == "land" && value < 1)
            throw new ValidationError("TERRAIN", "陸の高さは水面から1以上にしてください。");
        if (brush is not ("height" or "raise" or "lower" or "water" or "land" or
            "groundOn" or "groundOff" or "airOn" or "airOff"))
            throw new ValidationError("BRUSH", "指定されたブラシはありません。");

        var touched = Stroke(map, cells, radius);
        if (touched.Count == 0) return;
        if (brush is "groundOn" or "groundOff" or "airOn" or "airOff")
        {
            bool ground = brush is "groundOn" or "groundOff";
            bool enable = brush is "groundOn" or "airOn";
            var source = ground ? regions.Ground : regions.Air;
            if (touched.All(i => source[i] == enable)) return;
            var mask = source.ToBuilder();
            foreach (int i in touched) mask[i] = enable;
            var updated = ground ? regions with { Ground = mask.ToImmutable() } : regions with { Air = mask.ToImmutable() };
            Apply(brush, Draft with { Regions = updated });
            return;
        }

        var heights = map.Heights.ToBuilder();
        var land = map.Land.ToBuilder();
        bool changed = false;
        foreach (int i in touched)
        {
            long height = brush switch
            {
                "raise" => (long)map.Heights[i] + value,
                "lower" => (long)map.Heights[i] - value,
                "land" => (long)map.SeaLevel + value,
                "water" => (long)map.SeaLevel - value,
                _ => value
            };
            if (height is < -64 or > 64)
                throw new ValidationError("TERRAIN", $"地点 ({i % map.Width}, {i / map.Width}) の高さは−64〜64の範囲にしてください。",
                    $"$.map.heights[{i}]");
            if (height == heights[i]) continue;
            heights[i] = (int)height;
            land[i] = height > map.SeaLevel;
            changed = true;
        }
        if (changed)
            Apply(brush, Draft with { Map = map with { Heights = heights.ToImmutable(), Land = land.ToImmutable() } });
    }

    private static HashSet<int> Stroke(FieldMap map, IEnumerable<(int X, int Z)> cells, int radius)
    {
        // Larger radii cover the entire grid. Bound the arithmetic before squaring.
        int r = Math.Min(radius, map.Width + map.Depth);
        HashSet<int> touched = [];
        foreach (var (x, z) in cells.Distinct())
        {
            if (!FieldDomain.InBounds(map, x, z))
                throw new ValidationError("BOUNDS", $"ブラシの中心 ({x}, {z}) がマップの範囲外です。");
            if (touched.Count == map.Heights.Length) continue;
            for (int row = Math.Max(z - r, 0); row <= Math.Min(z + r, map.Depth - 1); row++)
            for (int col = Math.Max(x - r, 0); col <= Math.Min(x + r, map.Width - 1); col++)
                if ((col - x) * (col - x) + (row - z) * (row - z) <= r * r)
                    touched.Add(row * map.Width + col);
        }
        return touched;
    }

    public void PutUnit(FieldUnit unit, UnitType? definition = null)
    {
        var catalog = Draft.UnitCatalog;
        if (definition != null && definition.Id == unit.Type && !catalog.Any(t => t.Id == unit.Type))
            catalog = catalog.Add(definition);
        var candidate = Draft with { UnitCatalog = catalog, Roster = Put(Draft.Roster, unit, x => x.Id) };
        FieldValidator.ValidateShape(candidate);
        var team = Draft.Teams.FirstOrDefault(t => t.Id == unit.Team);
        if (team != null)
        {
            int used = FieldGear.Spent(candidate, team.Id), limit = FieldGear.Budget(team);
            // A draft can be over budget after the limit is reduced. Allow reductions to repair it.
            if (used > limit && used > FieldGear.Spent(Draft, team.Id))
                throw new ValidationError("BUDGET", $"陣営 {team.Id} の予算を {used - limit} 超えます（{used} / {limit}）", "$.roster");
        }
        Apply("駒", candidate);
    }

    public void PutTeam(FieldTeam team) =>
        Apply("陣営", Draft with { Teams = Put(Draft.Teams, team, x => x.Id) });

    public void PutTask(FieldTask task) =>
        Apply("課題", Draft with { Tasks = Put(Draft.Tasks, task, x => x.Id) });

    public void PutSlot(FieldSlot slot) =>
        Apply("配置候補", Draft with { Slots = Put(Draft.Slots, slot, x => x.Id) });

    public void Delete(string kind, string id) => Apply("削除", kind switch
    {
        "unit" => Draft with { Roster = Remove(Draft.Roster, id, x => x.Id) },
        "team" => Draft with { Teams = Remove(Draft.Teams, id, x => x.Id) },
        "task" => Draft with { Tasks = Remove(Draft.Tasks, id, x => x.Id) },
        "slot" => Draft with { Slots = Remove(Draft.Slots, id, x => x.Id) },
        _ => throw new ValidationError("KIND", "削除する対象の種類が不明です。")
    });

    public void DuplicateUnit(string id, string newId, Cell position)
    {
        var original = Draft.Roster.FirstOrDefault(u => u.Id == id)
            ?? throw new ValidationError("MISSING", "複製元の駒がありません。", "$.roster");
        if (Draft.Roster.Any(u => u.Id == newId))
            throw new ValidationError("DUP_ID", "複製先の駒のIDが使用されています。", "$.roster");
        PutUnit(original with { Id = newId, Position = position });
    }

    private static ImmutableArray<T> Put<T>(ImmutableArray<T> items, T item, Func<T, string> key) where T : class
    {
        string id = key(item);
        for (int i = 0; i < items.Length; i++)
            if (key(items[i]) == id)
                return items[i].Equals(item) ? items : items.SetItem(i, item);
        return items.Add(item);
    }

    private static ImmutableArray<T> Remove<T>(ImmutableArray<T> items, string id, Func<T, string> key)
    {
        for (int i = 0; i < items.Length; i++)
            if (key(items[i]) == id) return items.RemoveAt(i);
        throw new ValidationError("MISSING", "削除するIDが見つかりません。");
    }
}
