using System.Collections.Immutable;
using System.Globalization;

namespace Parallax.Core.Fields;

/// <summary>A value-only program compiled from one participant's equipment.</summary>
public sealed record ArenaProfile(int MaxHp, int MaxEnergy, int Power, int Guard, int Regen, int Healing,
    string Cycle, string Tactic, int Style, int Accent, int Technique, int Charm);

/// <summary>Sport terminals are optional. A console alone boots with a built-in deck and a basic routine.</summary>
public static class ArenaGear
{
    public const int PresetCount = 10;

    private sealed record Part(string Name, int Price, string Effect = "", int Hp = 0, int Energy = 0,
        int Power = 0, int Guard = 0, int Regen = 0, int Healing = 0, string Cards = "");

    private static readonly Part[] Consoles =
    [
        new("アトラス", 10, Hp: 6, Power: 1),
        new("ポラリス", 11, Energy: 2, Guard: 1),
        new("フレア", 14, Hp: -6, Power: 4),
        new("カスケード", 13, Energy: 2, Healing: 5),
        new("ハーバー", 13, Hp: 12, Guard: 1),
        new("ソネット", 11, Hp: -5, Regen: 1),
        new("オーロラ", 14, Power: 2, Healing: 4),
        new("ノクターン", 12, Hp: 10, Energy: 2),
        new("ステラ", 15, Energy: 3, Power: 2),
        new("オービット", 9, Hp: 4, Healing: 3)
    ];
    private static readonly Part[] Decks =
    [
        new("朝焼け", 5, Cards: "光波葉光波"),
        new("潮目", 5, Cards: "波葉光波葉"),
        new("木漏れ日", 5, Cards: "葉光波葉光"),
        new("白夜", 7, Cards: "光光葉光波"),
        new("群青", 6, Cards: "波波光波葉"),
        new("常緑", 5, Cards: "葉葉波葉光"),
        new("水鏡", 6, Cards: "波光葉光波"),
        new("夕凪", 6, Cards: "光葉波波光"),
        new("風紋", 5, Cards: "葉波光光葉"),
        new("万華鏡", 6, Cards: "波光波葉葉")
    ];
    private static readonly Part[] Charms =
    [
        new("日輪", 6, "光のとき強さ +4"),
        new("月の雫", 6, "波のとき強さ +4"),
        new("若芽", 6, "葉のとき強さ +4"),
        new("合わせ鏡", 5, "同じ札を連続で出すと強さ +5"),
        new("虹色石", 7, "直前の札と違うと強さ +2"),
        new("星の砂", 5, "満タンの EN で出す札は強さ +5"),
        new("残り火", 6, "残り HP が半分以下で強さ +4"),
        new("結び紐", 6, "直前の手が回復なら強さ +5"),
        new("砂時計", 5, "札を3枚出すごとに強さ +5"),
        new("雪結晶", 5, "相性が同じとき強さ +4")
    ];
    private static readonly Part[] Cells =
    [
        new("乾電池", 2, Energy: 2),
        new("薄型セル", 4, Energy: 4),
        new("二連セル", 6, Energy: 6),
        new("大容量セル", 8, Energy: 9),
        new("循環セル", 8, Energy: 1, Regen: 1),
        new("回生セル", 9, Hp: -5, Energy: 4, Regen: 1),
        new("長寿命セル", 6, Hp: 5, Energy: 3),
        new("蓄熱セル", 5, Energy: 2, Healing: 4),
        new("発光セル", 6, Energy: 2, Power: 1),
        new("堅牢セル", 7, Energy: 3, Guard: 1)
    ];
    private static readonly Part[] Vests =
    [
        new("軽量ベスト", 3, Hp: 6),
        new("メッシュ", 5, Hp: 8, Energy: 1),
        new("フェルト", 7, Hp: 12, Healing: 2),
        new("キルト", 7, Hp: 8, Guard: 1),
        new("コルク", 8, Hp: 4, Guard: 2),
        new("ラミネート", 10, Hp: -2, Guard: 3),
        new("パッド入り", 9, Hp: 19),
        new("編み込み", 7, Hp: 4, Healing: 6),
        new("反射ベスト", 8, Hp: 6, Power: 1),
        new("保温ベスト", 9, Hp: 10, Guard: 1, Healing: 3)
    ];
    private static readonly Part[] Routines =
    [
        new("順送り", 2, "札を左から順に出す"),
        new("逆送り", 2, "札を右から順に出す"),
        new("一枚飛ばし", 3, "一枚ずつ飛ばして巡回する"),
        new("二連奏", 3, "各札を二回ずつ出す"),
        new("温存", 4, "EN が 2 以下なら先に回復する"),
        new("立て直し", 5, "HP が 35% 以下なら一手おきに回復"),
        new("節約", 4, "EN が足りなければ次の使える札を探す"),
        new("交互奏", 3, "直前と違う札を優先する"),
        new("折り返し", 3, "端まで進むと逆向きに巡回する"),
        new("全開", 5, "満充電のときは消費の大きい札を優先")
    ];
    private static readonly (string Slot, ImmutableArray<string> Sockets, Part[] Specs)[] Groups =
    [
        ("arena", ["deck", "cell", "vest", "mind"], Consoles),
        ("deck", ["charm"], Decks), ("charm", [], Charms),
        ("cell", [], Cells), ("vest", [], Vests), ("mind", [], Routines)
    ];
    private static string Key(string slot, int number) => slot + "-" + number.ToString("D2", CultureInfo.InvariantCulture);
    public static ImmutableArray<GearPart> Parts { get; } =
        [.. Groups.SelectMany(g => g.Specs.Select((p, i) => new GearPart(Key(g.Slot, i + 1), g.Slot, p.Price, g.Sockets)))];
    private static readonly Dictionary<string, (Part Part, int Number)> Lookup = Groups
        .SelectMany(g => g.Specs.Select((p, i) => (Id: Key(g.Slot, i + 1), Part: p, Number: i + 1)))
        .ToDictionary(p => p.Id, p => (p.Part, p.Number), StringComparer.Ordinal);

    public static string Name(string part) => Lookup[part].Part.Name;
    public static string Description(string part)
    {
        var p = Lookup[part].Part;
        if (p.Effect != "") return p.Effect;
        if (p.Cards != "") return "札の並び　" + p.Cards;
        var effects = new List<string>(3);
        void Show(string name, int stat)
        {
            if (stat != 0) effects.Add(name + stat.ToString("+0;-0", CultureInfo.InvariantCulture));
        }
        Show("HP", p.Hp);
        Show("EN", p.Energy);
        Show("強さ", p.Power);
        Show("守り", p.Guard);
        Show("充電", p.Regen);
        Show("回復", p.Healing);
        return string.Join("  ", effects);
    }

    public static ArenaProfile? Profile(GearNode root)
    {
        if (root.At("arena") is not { } console) return null;
        int hp = 66, energy = 6, power = 13, guard = 1, regen = 1, healing = 9;
        void Apply(GearNode? node)
        {
            if (node == null) return;
            var p = Lookup[node.Part].Part;
            hp += p.Hp;
            energy += p.Energy;
            power += p.Power;
            guard += p.Guard;
            regen += p.Regen;
            healing += p.Healing;
        }
        Apply(console);
        Apply(console.At("cell"));
        Apply(console.At("vest"));
        if (CargoGear.Profile(root) is { } cargo)
        {
            hp += cargo.Hp;
            energy += cargo.Energy;
            guard += cargo.Guard;
            healing += cargo.Healing;
        }
        var deck = console.At("deck");
        int style = Lookup[console.Part].Number - 1;
        int charm = deck?.At("charm") is { } badge ? Lookup[badge.Part].Number : 0;
        int technique = console.At("mind") is { } mind ? Lookup[mind.Part].Number : 0;
        return new(hp, energy, power, guard, regen, healing,
            deck != null ? Lookup[deck.Part].Part.Cards : "光波葉波光",
            technique == 0 ? "標準" : Routines[technique - 1].Name,
            style, charm == 0 ? style : charm - 1, technique, charm);
    }

    // Each column is a permutation. The ten examples showcase the entire catalogue.
    private static readonly (string Name, int Deck, int Charm, int Cell, int Vest, int Mind)[] Kits =
    [
        ("朝の光", 1, 1, 2, 4, 1), ("水の輪", 2, 2, 1, 2, 2), ("木々の歌", 3, 3, 9, 7, 3),
        ("双子星", 4, 4, 8, 8, 4), ("七色の潮", 5, 5, 5, 3, 8), ("星の庭", 6, 6, 6, 1, 10),
        ("夕映え", 7, 7, 10, 10, 6), ("風待ち", 8, 8, 3, 6, 5), ("時の環", 9, 9, 4, 9, 7),
        ("氷の鏡", 10, 10, 7, 5, 9)
    ];
    public static string PresetName(int index) => Kits[index].Name;
    public static GearNode Preset(GearNode root, int index)
    {
        if ((uint)index >= PresetCount) throw new ArgumentOutOfRangeException(nameof(index));
        var kit = Kits[index];
        return FieldGear.Replace(root, "arena", new(Key("arena", index + 1),
        [
            new(Key("deck", kit.Deck), [new(Key("charm", kit.Charm), [])]),
            new(Key("cell", kit.Cell), []), new(Key("vest", kit.Vest), []), new(Key("mind", kit.Mind), [])
        ]));
    }
}
