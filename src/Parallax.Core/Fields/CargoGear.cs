using System.Collections.Immutable;
using System.Globalization;

namespace Parallax.Core.Fields;

/// <summary>Only appearance codes and point modifiers. Zero means an empty optional attachment.</summary>
public sealed record CargoProfile(int Pack, int Roll, int Supply, int Cover, int Hp, int Energy, int Guard, int Healing);

public static class CargoGear
{
    public const int PresetCount = 10;
    private sealed record Item(string Name, int Price, int Hp = 0, int Energy = 0, int Guard = 0, int Healing = 0,
        string Detail = "");
    private static readonly Item[] Bags =
    [
        new("小型バッグ", 3, Hp: 2),
        new("遠征ザック", 6, Hp: 6, Energy: -1),
        new("角型ケース", 5, Guard: 1, Hp: -3),
        new("防水バッグ", 4, Energy: 1),
        new("帆布バッグ", 5, Hp: 3, Healing: 1),
        new("断熱ケース", 5, Energy: 1, Healing: 1),
        new("収納カゴ", 3, Healing: 2),
        new("救護バッグ", 6, Hp: 2, Healing: 3),
        new("山岳ザック", 7, Hp: 4, Energy: 1),
        new("輸送ケース", 7, Hp: 1, Guard: 1, Energy: -1)
    ];
    private static readonly Item[] Rolls =
    [
        new("毛布", 2, Hp: 1, Healing: 1),
        new("銀マット", 3, Energy: 1, Hp: -1),
        new("雨よけ", 3, Hp: 2),
        new("シュラフ", 5, Hp: 4, Healing: 1),
        new("帆布シート", 4, Hp: 3),
        new("折り畳み座布団", 2, Healing: 1),
        new("遮光シート", 5, Energy: 1, Healing: 2),
        new("浮力マット", 5, Hp: 2, Energy: 1),
        new("タオル束", 3, Healing: 2),
        new("テント袋", 5, Hp: 6, Energy: -1)
    ];
    private static readonly Item[] Supplies =
    [
        new("水筒", 3, Energy: 1),
        new("保温瓶", 5, Hp: 3, Healing: 2),
        new("飲料缶", 4, Energy: 2, Hp: -2),
        new("給水袋", 5, Energy: 2),
        new("弁当箱", 5, Hp: 4),
        new("携行食", 3, Hp: 2),
        new("果物袋", 4, Hp: 2, Healing: 1),
        new("救急ポーチ", 6, Healing: 4),
        new("チョコバー", 2, Healing: 1),
        new("茶葉缶", 4, Healing: 2, Hp: 1)
    ];
    private static readonly Item[] Covers =
    [
        new("オリーブ", 1, Detail: "落ち着いた黄緑色のカバー"),
        new("砂色", 1, Detail: "淡い砂色のカバー"),
        new("青灰", 1, Detail: "灰色がかった青のカバー"),
        new("雪白", 1, Detail: "明るい白のカバー"),
        new("森の斑点柄", 2, Detail: "緑を基調にした斑点模様"),
        new("赤褐色", 1, Detail: "深い赤茶色のカバー"),
        new("山吹", 1, Detail: "鮮やかな黄色のカバー"),
        new("救護オレンジ", 1, Detail: "鮮やかなオレンジ色のカバー"),
        new("藍色", 1, Detail: "濃い藍色のカバー"),
        new("黒鉛", 1, Detail: "黒に近い灰色のカバー")
    ];
    private static readonly (string Slot, ImmutableArray<string> Sockets, Item[] Items)[] Groups =
    [
        ("pack", ["roll", "supply", "cover"], Bags), ("roll", [], Rolls),
        ("supply", [], Supplies), ("cover", [], Covers)
    ];
    private static string Key(string slot, int number) => slot + "-" + number.ToString("D2", CultureInfo.InvariantCulture);
    public static ImmutableArray<GearPart> Parts { get; } =
        [.. Groups.SelectMany(g => g.Items.Select((p, i) => new GearPart(Key(g.Slot, i + 1), g.Slot, p.Price, g.Sockets)))];
    private static readonly Dictionary<string, (Item Spec, int Number)> Lookup = Groups
        .SelectMany(g => g.Items.Select((p, i) => (Id: Key(g.Slot, i + 1), Item: p, Number: i + 1)))
        .ToDictionary(p => p.Id, p => (p.Item, p.Number), StringComparer.Ordinal);

    public static string Name(string part) => Lookup[part].Spec.Name;
    public static string Description(string part)
    {
        var p = Lookup[part].Spec;
        if (p.Detail != "") return p.Detail + "（外観のみ）";
        var details = new List<string>(3);
        void Show(string name, int stat)
        {
            if (stat != 0) details.Add(name + stat.ToString("+0;-0", CultureInfo.InvariantCulture));
        }
        Show("HP", p.Hp);
        Show("EN", p.Energy);
        Show("守り", p.Guard);
        Show("回復", p.Healing);
        return "模擬戦　" + string.Join("  ", details);
    }

    public static CargoProfile? Profile(GearNode root)
    {
        if (root.At("pack") is not { } bag) return null;
        int hp = 0, energy = 0, guard = 0, healing = 0;
        int Apply(GearNode? node)
        {
            if (node == null) return 0;
            var (item, index) = Lookup[node.Part];
            hp += item.Hp;
            energy += item.Energy;
            guard += item.Guard;
            healing += item.Healing;
            return index;
        }
        int pack = Apply(bag), roll = Apply(bag.At("roll")), supply = Apply(bag.At("supply")), cover = Apply(bag.At("cover"));
        return new(pack, roll, supply, cover, hp, energy, guard, healing);
    }

    private static readonly (string Name, int Roll, int Supply, int Cover)[] Kits =
    [
        ("日帰り", 6, 1, 1), ("野営", 4, 6, 5), ("街歩き", 2, 9, 10), ("水辺", 8, 4, 3),
        ("野外観察", 5, 10, 6), ("昼食", 7, 5, 2), ("ピクニック", 9, 7, 7), ("救護", 1, 8, 8),
        ("山小屋", 10, 2, 4), ("長距離移動", 3, 3, 9)
    ];
    public static string PresetName(int index) => Kits[index].Name;
    public static GearNode Preset(GearNode root, int index)
    {
        if ((uint)index >= PresetCount) throw new ArgumentOutOfRangeException(nameof(index));
        var kit = Kits[index];
        return FieldGear.Replace(root, "pack", new(Key("pack", index + 1),
        [
            new(Key("roll", kit.Roll), []), new(Key("supply", kit.Supply), []), new(Key("cover", kit.Cover), [])
        ]));
    }
}
