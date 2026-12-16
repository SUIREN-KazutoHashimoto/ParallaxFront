using Godot;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private Label linkStatus = null!, gearTotal = null!, gearBalance = null!;
    private LineEdit gearBudget = null!;
    private Button gearApply = null!, gearReset = null!;
    private readonly Dictionary<string, OptionButton> sockets = [];
    private readonly List<Button> focusUnits = [];

    private void ExerciseOverview()
    {
        Text(body, "海峡合同演習", 0, 63, 320, 40, 21, White, Bold);
        Text(body, "選ぶと接近して追従します。", 0, 105, 320, 30, 14, Muted);
        focusUnits.Clear();
        foreach (string shape in new[] { "infantry", "tank", "carrier", "jet", "ship" })
        {
            var type = Draft.UnitCatalog.FirstOrDefault(t => t.ShapeId == shape);
            var u = Draft.Roster.FirstOrDefault(p => p.Type == type?.Id);
            if (u == null || type == null) continue;
            string label = $"{Short(u.Id, 5)}      {Short(content.NameOf(type), 6)}      /      {FieldBoard.LayerName(type.Layer)}";
            focusUnits.Add(Button(body, label, 0, 150 + 49 * focusUnits.Count, 320, 42,
                () => { Select(u.Id); board.Visit(true); }, 16));
        }
        Button(body, "初期配置・装備へ   →", 0, 410, 320, 46, () => SetupTab(1), 16);
        summary = Text(body, $"{Draft.Map.Width * 16} × {Draft.Map.Depth * 16} m     {Draft.Roster.Length} 駒     {Draft.Tasks.Length} 課題",
            0, 468, 320, 32, 15, Mint, Bold);
        Text(body, "固定マップです。地形は編集できます。", 0, 506, 320, 30, 14, Muted);
    }

    private static string PartName(string? part) => part switch
    {
        "radio" => "無線機", "courier" => "伝令", "all" => "全課題", "regular" => "通常のみ", "bonus" => "ボーナスのみ",
        "chart" => "地図端末", "stripe" => "識別帯", "pennant" => "部隊章", "sun" => "太陽", "wave" => "波",
        _ => "なし"
    };

    private static string KitSummary(GearNode root)
    {
        var link = root.At("link");
        var channel = link?.At("channel");
        string notice = channel == null ? "受信なし" : $"{PartName(link!.Part)}・{PartName(channel.Part)}";
        return notice + "    /    " + (root.At("map") == null ? "地図なし" : "地図あり");
    }

    private static int Without(FieldScenario s, FieldTeam team, FieldUnit? unit)
    {
        int others = FieldGear.Spent(s, team.Id);
        if (unit?.Team == team.Id && s.UnitCatalog.FirstOrDefault(t => t.Id == unit.Type) is { } type)
            others -= FieldGear.Cost(unit, type);
        return others;
    }

    private void SetupEquipment()
    {
        int index = selectedIndex;
        var u = Draft.Roster[index];
        var team = Draft.Teams.First(t => t.Id == u.Team);
        var type = Draft.UnitCatalog.Single(t => t.Id == u.Type);
        EquipmentDialog(u.Id, content.NameOf(type), type, team, Without(Draft, team, u), FieldGear.Loadout(u),
            (gear, limit) =>
            {
                var candidate = Draft with
                {
                    Teams = Draft.Teams.Replace(team, team with { Budget = limit }),
                    Roster = Draft.Roster.SetItem(index, u with { Equipment = gear })
                };
                Edit(candidate);
                Notify($"{Short(u.Id, 14)}    {KitSummary(gear)}");
            }, true);
    }

    private void EquipmentDialog(string id, string name, UnitType type, FieldTeam team, int others, GearNode gear,
        Action<GearNode, int> apply, bool setupBudget)
    {
        var p = Modal($"装備・予算     /     {Short(id, 12)}    {Short(name, 14)}",
            "親を外すと、その下の部品も外れます。互換性のある部品は交換後も引き継ぎます。", 872, 623);
        int price = FieldGear.BaseCost(type.ShapeId);
        var rows = new (string Key, string Title, int Y, string[] Options)[]
        {
            ("link", "通知経路", 127, ["none", "radio", "courier"]),
            ("link/channel", "受信設定", 187, ["none", "all", "regular", "bonus"]),
            ("map", "移動", 259, ["none", "chart"]),
            ("trim", "外観", 331, ["none", "stripe", "pennant"]),
            ("trim/badge", "紋様", 391, ["none", "sun", "wave"])
        };
        Rect(p, 479, 114, 1, 389, Line);
        Rect(p, 30, 243, 421, 1, Line);
        Rect(p, 30, 315, 421, 1, Line);
        var state = Text(p, "", 30, 450, 435, 72, 15, Muted);
        Text(p, "配置コスト", 511, 115, 200, 32, 18, Mint, Bold);
        Text(p, "本体", 511, 160, 110, 30, 16, Muted);
        Text(p, $"{price} 点", 626, 160, 212, 30, 16, White, Bold, Right);
        Text(p, "装備", 511, 201, 110, 30, 16, Muted);
        var parts = Text(p, "", 626, 201, 212, 30, 16, White, Bold, Right);
        Rect(p, 511, 244, 327, 1, Line);
        Text(p, "この駒", 511, 255, 110, 42, 17, White, Bold);
        gearTotal = Text(p, "", 626, 255, 212, 42, 22, Gold, Bold, Right);
        Text(p, $"{Short(team.Name, 10)} の予算", 511, 321, 190, 42, 15, White, Bold);
        gearBudget = Plain(p, 706, 321, 132, 42, FieldGear.Budget(team).ToString(), 7);
        gearBudget.Editable = setupBudget;
        var spent = Text(p, "", 511, 382, 327, 34, 16, White, Bold);
        gearBalance = Text(p, "", 511, 422, 327, 36, 17, Mint, Bold);
        var bar = Rect(p, 511, 469, 327, 6, Line);
        var progress = Rect(p, 511, 469, 327, 6, Mint);
        Text(p, setupBudget ? "陣営全体で本体と装備を合算します。" : "予算は「陣営」タブで変更します。",
            511, 485, 327, 34, 14, Muted);
        Rect(p, 30, 532, 808, 1, Line);
        gearReset = Button(p, "標準装備に戻す", 30, 548, 199, 51, () => { gear = FieldGear.Default; Update(); }, 16);
        Text(p, setupBudget ? "閉じると変更を破棄します。" : "選択後、駒の変更を適用します。", 248, 548, 329, 51, 14, Muted);
        gearApply = Button(p, setupBudget ? "変更を適用" : "この装備を選択", 591, 548, 247, 51, () => Guard(() =>
        {
            Update();
            if (gearApply.Disabled || !int.TryParse(gearBudget.Text, out int budget)) return;
            apply(gear, budget);
            CloseDialog();
        }), 17, true);

        sockets.Clear();
        foreach (var row in rows)
        {
            int indent = row.Key.Contains('/') ? 26 : 0;
            if (indent > 0)
            {
                Rect(p, 38, row.Y - 6, 2, 29, Line);
                Rect(p, 38, row.Y + 21, 11, 2, Line);
            }
            Text(p, row.Title, 30 + indent, row.Y, 113, 44, 16, indent > 0 ? Muted : White, Bold);
            var choices = row.Options.Select(code => code == "none" ? "なし" : $"{PartName(code)}     +{FieldGear.Spec(code).Price} 点");
            var b = sockets[row.Key] = Option(p, 157 + indent, row.Y, 294 - indent, 44, choices, 0);
            b.ItemSelected += n =>
            {
                if (b.Disabled) return;
                gear = FieldGear.Swap(gear, row.Key, row.Options[(int)n]);
                Update();
            };
        }
        gearBudget.TextChanged += _ => Update();
        void Update()
        {
            foreach (var row in rows)
            {
                var slot = sockets[row.Key];
                bool enabled = row.Key switch
                {
                    "link/channel" => gear.At("link") != null,
                    "trim/badge" => gear.At("trim")?.Part == "pennant",
                    _ => true
                };
                GearNode? node = gear;
                foreach (var key in row.Key.Split('/')) node = node?.At(key);
                slot.Select(Array.IndexOf(row.Options, node?.Part ?? "none"));
                slot.Disabled = !enabled;
            }
            var link = gear.At("link");
            string receive = link?.At("channel") == null ? "新しい課題は届きません。" :
                link.Part == "courier" ? "伝令は通常の遅延に 1.2 秒を加えます。" : "公開課題の通知を受け取ります。";
            state.Text = receive + "\n" + (gear.At("map") == null ? "地図がないため待機します。" : "受信済みの課題から行き先を選びます。");
            int cost = FieldGear.Cost(gear);
            parts.Text = $"+{cost} 点";
            gearTotal.Text = $"{price + cost} 点";
            int total = others + price + cost;
            spent.Text = $"陣営合計     {total} 点";
            bool valid = int.TryParse(gearBudget.Text, out int limit) && limit is >= 0 and <= FieldGear.MaxBudget;
            bool excess = total > limit;
            gearBalance.Text = !valid ? "0 〜 1000000 の整数で指定します" :
                excess ? $"{total - limit} 点超過" : $"残り   {limit - total} 点";
            var tint = excess || !valid ? Red : Mint;
            Tint(gearBalance, tint);
            progress.Color = tint;
            progress.Size = new(bar.Size.X * Mathf.Clamp(total / (float)Math.Max(1, limit), 0, 1), 6);
            // In the editor a staged loadout may repair an already over-budget draft incrementally.
            // PutUnit always checks the final candidate, including a selected replacement type.
            gearApply.Disabled = !valid || setupBudget && excess;
        }
        Update();
    }
}
