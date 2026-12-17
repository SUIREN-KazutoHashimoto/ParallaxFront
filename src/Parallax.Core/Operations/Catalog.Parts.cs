namespace Parallax.Core.Operations;

public static partial class Catalog
{
    // Scores are unitless game modifiers. Neither definitions nor fitted parts hold simulation references.
    private enum Effect { Action, Strength, Protection, Message, Storage, Ammo, Supply, Aid, Seat }
    private sealed record Family(string Id, string Name, int Cost, int Mass, int Rating, int Size,
        Effect Effect, bool Stack = false);

    // The cost and mass here describe variant 2. A stack holds packs, not individual rounds.
    private static readonly Family[] Definitions =
    [
        new("pistol", "拳銃", 5, 3, 2, 2, Effect.Action),
        new("rifle", "小銃", 9, 6, 4, 3, Effect.Action),
        new("smg", "短機関銃", 8, 5, 3, 4, Effect.Action),
        new("precision", "精密射撃銃", 13, 8, 5, 2, Effect.Action),
        new("light", "軽機関銃", 15, 10, 5, 4, Effect.Action),
        new("heavy", "重機関銃", 21, 14, 7, 3, Effect.Action),

        new("rocket", "携行ロケット", 14, 9, 5, 2, Effect.Action),
        new("launcher", "擲弾発射器", 11, 7, 3, 2, Effect.Action),
        new("grenade", "グレネード", 4, 2, 2, 1, Effect.Action, true),
        new("smoke", "発煙弾", 5, 2, 3, 1, Effect.Protection, true),
        new("flare", "照明弾", 4, 2, 1, 2, Effect.Message, true),
        new("mine", "地雷", 7, 4, 3, 1, Effect.Action, true),

        new("vehicle", "車載機関銃", 19, 12, 5, 4, Effect.Action),
        new("cannon", "機関砲", 28, 15, 7, 3, Effect.Action),
        new("main", "戦車砲", 52, 26, 9, 5, Effect.Action),
        new("airgun", "航空機関砲", 36, 14, 7, 4, Effect.Action),
        new("naval", "艦砲", 88, 41, 10, 6, Effect.Action),
        new("torpedo", "魚雷", 47, 22, 7, 3, Effect.Action),

        new("aam", "空対空ミサイル", 29, 12, 4, 2, Effect.Action),
        new("agm", "空対地ミサイル", 33, 14, 5, 2, Effect.Action),
        new("sam", "地対空ミサイル", 35, 14, 5, 3, Effect.Action),
        new("ssm", "地対地ミサイル", 37, 15, 6, 2, Effect.Action),
        new("asm", "対艦ミサイル", 42, 18, 6, 3, Effect.Action),
        new("rack", "搭載架", 17, 9, 2, 3, Effect.Strength),

        new("radar", "レーダー", 19, 8, 5, 3, Effect.Message),
        new("sonar", "ソナー", 21, 10, 5, 4, Effect.Message),
        new("optics", "光学機器", 7, 3, 2, 2, Effect.Strength),
        new("night", "暗視装置", 8, 4, 3, 2, Effect.Message),
        new("vest", "個人防具", 8, 7, 4, 2, Effect.Protection),
        new("armor", "追加装甲", 33, 24, 7, 3, Effect.Protection),

        new("ammo", "小火器弾", 6, 4, 2, 12, Effect.Ammo, true),
        new("shell", "砲弾", 13, 10, 4, 14, Effect.Ammo, true),
        new("medical", "救急品", 4, 3, 2, 2, Effect.Aid, true),
        new("repair", "修理資材", 11, 6, 4, 6, Effect.Supply, true),
        new("supply", "補給コンテナ", 18, 15, 5, 24, Effect.Supply, true),
        new("fire", "消火装置", 10, 6, 3, 3, Effect.Protection),

        new("radio", "通信端末", 5, 3, 3, 2, Effect.Message),
        new("relay", "通信モジュール", 4, 2, 2, 2, Effect.Message),
        new("map", "地図端末", 5, 3, 2, 3, Effect.Message),
        new("memory", "記録媒体", 3, 2, 2, 2, Effect.Message),

        new("pack", "携行装備", 5, 3, 2, 8, Effect.Storage),
        new("pouch", "追加収納", 4, 2, 2, 4, Effect.Storage),
        new("power", "電源装置", 7, 4, 2, 2, Effect.Message),
        new("cell", "蓄電池", 4, 3, 1, 3, Effect.Message),

        new("bay", "輸送区画", 26, 15, 3, 12, Effect.Storage),
        new("seat", "座席", 13, 6, 3, 8, Effect.Seat),
        new("rescue", "救助設備", 19, 8, 4, 6, Effect.Aid),
        new("stretcher", "搬送設備", 10, 5, 2, 3, Effect.Seat),
        new("recovery", "回収設備", 22, 14, 5, 6, Effect.Supply),
        new("link", "接続ユニット", 12, 6, 3, 2, Effect.Storage)
    ];

    private static IEnumerable<Part> Variations(Family f)
    {
        // Light sheds mass; expansion favours volume, reinforcement favours rating, composite balances both.
        yield return Make("1", "軽量型", -1, -1, -1, -1);
        yield return Make("2", "標準型", 0, 0, 0, 0);
        yield return Make("3", "拡張型", 2, 3, 1, 6);
        yield return Make("4", "強化型", 4, 2, 4, 2);
        yield return Make("5", "複合型", 7, 1, 2, 1);
        Part Make(string suffix, string name, int price, int mass, int rating, int size) =>
            new(f.Id + "-" + suffix, f.Name + "・" + name, f.Id, f.Cost + price,
                f.Mass + mass, Math.Max(1, f.Rating + rating), Math.Max(1, f.Size + size));
    }

    public static Part[] Parts { get; } = Definitions.SelectMany(Variations).ToArray();
    private static readonly Dictionary<string, Family> ByFamily = Definitions.ToDictionary(f => f.Id, StringComparer.Ordinal);
    private static readonly Dictionary<string, Part> ById = Parts.ToDictionary(p => p.Id, StringComparer.Ordinal);

    public static Part Get(string partId) =>
        partId != null && ById.TryGetValue(partId, out var part) ? part : throw new ArgumentException("未登録の部品です。");
    private static Family Spec(string family) =>
        family != null && ByFamily.TryGetValue(family, out var spec) ? spec : throw new ArgumentException("未登録の装備分類です。");
    public static string FamilyName(string family) => Spec(family).Name;
    public static bool Stackable(string family) => Spec(family).Stack;

    // Edges form an acyclic graph. A mount's own ID identifies an instance, independently of the catalog ID.
    private static string[] Children(Kind kind, string family) => family switch
    {
        "radio" => ["relay"],
        "map" => ["memory"],
        "power" => ["cell"],
        "pack" => ["pouch", "medical", "ammo", "grenade", "smoke", "flare", "mine"],
        "bay" => ["seat", "supply", "repair", "medical"],
        "recovery" => ["link"],
        "rescue" => ["stretcher", "medical"],
        "aam" or "agm" or "asm" or "sam" or "ssm" => ["radar"],
        "rack" => BodyOf(kind).Domain switch
        {
            Domain.Air => ["aam", "agm", "asm"],
            Domain.Ground => ["sam", "ssm"],
            _ => ["asm", "sam"]
        },
        _ => []
    };

    public static string[] Choices(Kind kind, string? parentPart = null)
    {
        var body = BodyOf(kind);
        if (parentPart != null) return Children(kind, Get(parentPart).Family);
        List<string> families = ["radio", "map", "power", "optics", "night", "medical", "ammo", "pack"];
        if (kind == Kind.Infantry)
        {
            families.AddRange(["pistol", "rifle", "smg", "precision", "light", "heavy", "rocket", "launcher",
                "grenade", "smoke", "flare", "mine", "vest"]);
            return [.. families];
        }
        families.AddRange(["armor", "fire", "radar", "repair", "shell", "rack"]);
        if (body.Seats > 0) families.AddRange(["bay", "rescue", "supply"]);
        if (kind is Kind.Recovery or Kind.Support) families.Add("recovery");
        switch (body.Domain)
        {
            case Domain.Ground:
                families.AddRange(["vehicle", "cannon"]);
                if (kind is Kind.LightTank or Kind.Tank or Kind.HeavyTank) families.Add("main");
                break;
            case Domain.Air:
                families.Add("airgun");
                break;
            case Domain.Sea:
            case Domain.Sub:
                families.AddRange(["naval", "sonar", "torpedo"]);
                break;
        }
        return [.. families];
    }

    public static string[] Families(Kind kind)
    {
        HashSet<string> known = [];
        void Visit(string family)
        {
            if (!known.Add(family)) return;
            foreach (string child in Children(kind, family)) Visit(child);
        }
        foreach (string family in Choices(kind)) Visit(family);
        return [.. known.Order(StringComparer.Ordinal)];
    }
}
