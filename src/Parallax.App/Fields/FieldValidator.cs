using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Parallax.Core.Fields;

namespace Parallax.App.Fields;

public sealed record FieldIssue(string Path, string Code, string Message);

public static partial class FieldValidator
{
    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_-]{0,47}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
    [GeneratedRegex(@"\A[a-z][a-z0-9]*(?:\.[a-z][a-z0-9]*)+:[a-z][a-z0-9_-]{0,47}\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
    [GeneratedRegex(@"\A#[A-Fa-f0-9]{6}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ColorPattern();

    public static bool IsId(string? id) => id != null && IdPattern().IsMatch(id);
    public static bool IsKey(string? key) => key is { Length: <= 113 } && KeyPattern().IsMatch(key);
    public static bool IsColor(string? hex) => hex != null && ColorPattern().IsMatch(hex);
    public static bool IsLayer(string layer) => layer is "air" or "ground" or "surface" or "underwater";

    private static void Require(bool valid, string path, string message, string code = "FIELD")
    {
        if (!valid) throw new ValidationError(code, message, "$." + path);
    }

    public static void ValidatePreset(MapPreset p)
    {
        Require(p.Preset is "ground" or "sea" or "integrated", "generation.preset", "Unknown preset.");
        Require(p.GeneratorVersion == FieldScenario.Generator, "generation.generatorVersion", "Unsupported generator.", "VERSION");
        Require(p.Width is >= 12 and <= 128 && p.Depth is >= 12 and <= 128, "generation", "Expected 12–128 cells per axis.");
        Require(p.LandPercent is >= 0 and <= 100 && p.Relief is >= 2 and <= 24 && p.Seed >= 0,
            "generation", "Invalid land percentage, relief or seed.");
    }

    public static void ValidateType(UnitType t)
    {
        Require(IsId(t.Id) && IsKey(t.NameKey) && t.ColorKey == "team", "unitCatalog", "Invalid identifier, name key or color.");
        Require((t.Layer, t.ShapeId) is ("ground", "truck") or ("surface", "boat") or
                ("underwater", "sub") or ("air", "vtol") or ("ground", "infantry" or "tank" or "carrier") or
                ("air", "jet") or ("surface", "ship"), "unitCatalog", "Invalid layer or shape.");
        int slowest = t.ShapeId switch
        {
            "infantry" => 60, "tank" or "ship" or "carrier" => 30, _ => 10
        };
        Require(t.RuleId == "collect-v1" && t.StepTicks >= 1 && t.StepTicks <= slowest,
            "unitCatalog", "Unsafe or invalid movement rule.");
    }

    public static void ValidateScore(ScoreRule s)
    {
        Require(s.Limit is >= 1 and <= 100000 && s.CollectPoints is >= 1 and <= 1000 &&
                s.BonusPoints is >= 1 and <= 1000 && s.Simultaneous is "share" or "first",
            "scoreRule", "Invalid scoring or tie rule.");
    }

    // Structural requirements always hold, even in an unfinished draft.
    public static void ValidateShape(FieldScenario scenario)
    {
        var s = scenario;
        Require(s.SchemaVersion == 2 && s.Ruleset == FieldScenario.Rule && s.GeneratorVersion == FieldScenario.Generator,
            "schemaVersion", "Expected schema 2 and supported survey rules.", "VERSION");
        Require(IsId(s.ScenarioId) && s.MatchSeed >= 0, "scenarioId", "Invalid name or seed.");
        ValidatePreset(s.Generation);
        var m = s.Map;
        Require(m.Width == s.Generation.Width && m.Depth == s.Generation.Depth, "map", "Grid and recipe sizes differ.");
        int cells = m.Width * m.Depth;
        Require(m.Land.Length == cells && m.Heights.Length == cells &&
            s.Regions.Air.Length == cells && s.Regions.Ground.Length == cells, "map", "Incorrect grid size.");
        Require(m.SeaLevel is >= -48 and <= 48 && s.Regions.AirCeiling is >= 1 and <= 128 &&
            s.Regions.AirCeiling > m.SeaLevel, "regions", "Invalid sea level or ceiling.");
        for (int i = 0; i < cells; i++)
            if (m.Heights[i] is < -64 or > 64 || m.Land[i] != (m.Heights[i] > m.SeaLevel))
                throw new ValidationError("TERRAIN", "Land must be above the waterline.", $"$.map.heights[{i}]");
        Require(s.Environment.Hour is >= 0 and <= 23 && s.Environment.Weather is "clear" or "haze" or "rain",
            "environment", "Invalid hour or weather.");
        Require(s.TimeLimitSeconds is >= 1 and <= 3600, "timeLimitSeconds", "Expected 1 to 3600 seconds.");
        Require(s.PhaseTimesSeconds.Length <= 3600, "phaseTimesSeconds", "Schedule is too large.", "SIZE");
        Require(s.Teams.Length is >= 1 and <= 8 && s.Roster.Length <= 1024 && s.Slots.Length <= 4096 &&
            s.Tasks.Length <= 128 && s.UnitCatalog.Length is >= 1 and <= 128, "roster", "Invalid list size.", "SIZE");
        // Bound the product as well as each list, so anonymous inputs cannot multiply unbounded work.
        Require((long)s.Roster.Length * s.Tasks.Length <= 32768, "tasks", "Too many unit/task pairs.", "SIZE");
        ValidateScore(s.ScoreRule);
        ValidateList(s.Teams, "teams", t => t.Id, t =>
        {
            Require(t.Budget is null or >= 0 and <= FieldGear.MaxBudget, "teams", "Invalid team budget.", "BUDGET");
            Require(t.Name.Length is >= 1 and <= 48 && !t.Name.Any(char.IsControl) && IsColor(t.Color),
                "teams", "Invalid team name or color.");
            Require(t.Placement is "manual" or "localLlm" && t.Phase is "keep" or "manual" or "localLlm", "teams", "Invalid controller.");
        });
        ValidateList(s.UnitCatalog, "unitCatalog", t => t.Id, ValidateType);
        ValidateList(s.Roster, "roster", u => u.Id, u =>
        {
            Require(u.Equipment == null || FieldGear.Valid(u.Equipment), "roster", "Invalid equipment or socket.", "EQUIPMENT");
            Require(IsId(u.Team) && IsId(u.Type), "roster", "Invalid team or type reference.");
            Require(u.DelayTicks is >= 0 and <= 36000 && u.ReadyTick is >= 0 and <= 36000, "roster", "Invalid delay.");
        });
        ValidateList(s.Slots, "slots", p => p.Id, p =>
            Require(IsId(p.Team) && IsLayer(p.Layer), "slots", "Invalid slot type."));
        ValidateList(s.Tasks, "tasks", t => t.Id, t =>
            Require(t.Kind is "collect" or "bonus" && (IsLayer(t.Layer) || t.Layer == "any") &&
                t.OpensAt is >= 0 and <= 36000, "tasks", "Invalid task definition."));
    }

    private static void ValidateList<T>(ImmutableArray<T> list, string path, Func<T, string> id, Action<T> validate)
        where T : class
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < list.Length; i++)
        {
            var item = list[i];
            Require(item != null && IsId(id(item)), $"{path}[{i}]", "Missing item or invalid ID.", "ID");
            Require(seen.Add(id(item!)), $"{path}[{i}].id", "Duplicate ID.", "DUP_ID");
            validate(item!);
        }
    }

    public static ImmutableArray<FieldIssue> Inspect(FieldScenario s)
    {
        ValidateShape(s);
        var issues = ImmutableArray.CreateBuilder<FieldIssue>();
        void Issue(string path, string code, string message) => issues.Add(new("$." + path, code, message));
        int deadline = s.TimeLimitSeconds * FieldScenario.TickHz;
        int prior = 0;
        for (int i = 0; i < s.PhaseTimesSeconds.Length; i++)
        {
            int at = s.PhaseTimesSeconds[i];
            if (at <= prior || at > s.TimeLimitSeconds)
                Issue($"phaseTimesSeconds[{i}]", "PHASE_TIME", "作戦時刻は制限時間内の正の整数を昇順で指定してください");
            prior = at;
        }
        var teams = s.Teams.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        if (teams.Count < 2) Issue("teams", "TEAM", "陣営を2つ以上用意してください");
        foreach (var t in s.Teams)
            if (!s.Roster.Any(p => p.Team == t.Id)) Issue("roster", "EMPTY", $"陣営 {t.Id} に駒がありません");
        if (s.Tasks.Length == 0) Issue("tasks", "EMPTY", "公開課題を1つ以上配置してください");
        var catalog = s.UnitCatalog.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var occupied = new HashSet<Cell>();
        for (int i = 0; i < s.Roster.Length; i++)
        {
            var u = s.Roster[i];
            string at = $"roster[{i}]";
            if (!teams.Contains(u.Team)) Issue(at, "TEAM", $"{u.Id}　所属先がありません");
            if (!catalog.TryGetValue(u.Type, out var type)) Issue(at, "TYPE", $"{u.Id}　種類が未定義です");
            else if (!FieldDomain.Contains(s.Map, s.Regions, type.Layer, u.Position))
                Issue(at, "DOMAIN", $"{u.Id}　行動範囲または高さを確認してください");
            if (!occupied.Add(u.Position)) Issue(at, "OVERLAP", $"{u.Id}　別の駒と重なっています");
            if (u.ReadyTick > deadline) Issue(at, "TIME", $"{u.Id}　始動が制限時間を超えています");
        }
        foreach (var team in s.Teams)
        {
            int spent = FieldGear.Spent(s, team.Id);
            int budget = FieldGear.Budget(team);
            if (spent > budget) Issue("teams", "BUDGET", $"陣営 {team.Id}　予算を {spent - budget} 超過（{spent} / {budget}）");
        }
        occupied.Clear();
        for (int i = 0; i < s.Slots.Length; i++)
        {
            var p = s.Slots[i];
            if (!teams.Contains(p.Team) || !FieldDomain.Contains(s.Map, s.Regions, p.Layer, p.Position))
                Issue($"slots[{i}]", "DOMAIN", $"{p.Id}　候補位置を修正してください");
            if (!occupied.Add(p.Position)) Issue($"slots[{i}]", "OVERLAP", $"{p.Id}　候補位置が重なっています");
        }
        for (int i = 0; i < s.Tasks.Length; i++)
        {
            var t = s.Tasks[i];
            if (t.OpensAt > deadline || !s.UnitCatalog.Any(kind => (t.Layer == "any" || kind.Layer == t.Layer) &&
                FieldDomain.Contains(s.Map, s.Regions, kind.Layer, FieldDomain.At(s.Map, s.Regions, kind.Layer, t.X, t.Z))))
                Issue($"tasks[{i}]", "TASK", $"{t.Id}　課題の場所または公開時刻を確認してください");
        }
        return issues.ToImmutable();
    }

    public static FieldScenario Validate(FieldScenario s)
    {
        var issues = Inspect(s);
        if (issues.Length > 0) throw new ValidationError(issues[0].Code, issues[0].Message, issues[0].Path);
        return s;
    }
}
