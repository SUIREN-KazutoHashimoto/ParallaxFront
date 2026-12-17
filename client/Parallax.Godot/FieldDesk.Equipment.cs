using Godot;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private Label linkStatus = null!, gearTotal = null!, gearDelta = null!, gearBalance = null!;
    private LineEdit gearBudget = null!;
    private Button gearBaseTab = null!, gearApply = null!, gearReset = null!;
    private readonly Dictionary<string, OptionButton> sockets = [];
    private readonly List<Button> focusUnits = [];

    private void ExerciseOverview()
    {
        Text(body, ArenaMap ? "海峡模擬戦" : "海峡合同演習", 0, 63, 320, 40, 21, White, Bold);
        Text(body, ArenaMap ? "課題と模擬戦の合計点を競います。" : "選ぶと接近して追従します。", 0, 105, 320, 30, 14, Muted);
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
        Text(body, ArenaMap ? "3秒ごとに同時判定。KO で 3 点。" : "固定マップです。地形は編集できます。", 0, 506, 320, 30, 14, Muted);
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
        var p = Modal($"装備・予算     /     {Short(id, 12)}    {Short(name, 14)}", "", 872, 623);
        int price = FieldGear.BaseCost(type.ShapeId);
        var common = Add(p, new Control { MouseFilter = MouseFilterEnum.Ignore }, 0, 0, 479, 532);
        var arena = Add(p, new Control { MouseFilter = MouseFilterEnum.Ignore }, 0, 0, 479, 532);
        var cargo = Add(p, new Control { MouseFilter = MouseFilterEnum.Ignore }, 0, 0, 479, 532);
        gearBaseTab = Button(p, "通信・移動・外観", 30, 64, 147, 40, () => ShowGear(common), 15);
        gearArenaTab = Button(p, "模擬戦", 184, 64, 130, 40, () => ShowGear(arena), 15);
        gearCargoTab = Button(p, "携行品", 321, 64, 130, 40, () => ShowGear(cargo), 15);
        Text(p, "親を外すと下の部品も外れます。\n交換時は対応する部品を引き継ぎます。", 511, 59, 327, 48, 14, Muted);
        void ShowGear(Control selectedPane)
        {
            common.Visible = selectedPane == common;
            arena.Visible = selectedPane == arena;
            cargo.Visible = selectedPane == cargo;
            Paint(gearBaseTab, common.Visible);
            Paint(gearArenaTab, arena.Visible);
            Paint(gearCargoTab, cargo.Visible);
        }
        ShowGear(common);
        Rect(p, 479, 114, 1, 389, Line);
        Rect(common, 30, 243, 421, 1, Line);
        Rect(common, 30, 315, 421, 1, Line);
        var state = Text(common, "", 30, 450, 435, 72, 15, Muted);
        int originalCost = FieldGear.Cost(gear);
        Text(p, "配置コスト", 511, 115, 127, 32, 18, Mint, Bold);
        gearDelta = Text(p, "", 644, 115, 194, 32, 15, Muted, Bold, Right);
        gearDelta.TooltipText = "装備・予算を開いた時点からの装備費の変化です。";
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
        var budgetHelp = Text(p, "", 511, 485, 327, 34, 14, Muted);
        Rect(p, 30, 532, 808, 1, Line);
        var rows = new List<(string[] Path, string[] Options, OptionButton Choice)>();
        var kits = Enumerable.Range(0, ArenaGear.PresetCount)
            .Select(i => ArenaGear.Preset(FieldGear.Default, i).At("arena")!).ToArray();
        var packs = Enumerable.Range(0, CargoGear.PresetCount)
            .Select(i => CargoGear.Preset(FieldGear.Default, i).At("pack")!).ToArray();
        gearReset = Button(p, "標準装備に戻す", 30, 548, 199, 51, () => { gear = FieldGear.Default; Update(); }, 16,
            tooltip: "すべてのタブの装備を標準に戻します。");
        Text(p, setupBudget ? "閉じると変更を破棄します。" : "選択後、駒の変更を適用します。", 248, 548, 329, 51, 14, Muted);
        gearApply = Button(p, setupBudget ? "変更を適用" : "この装備を選択", 591, 548, 247, 51, () => Guard(() =>
        {
            Update();
            if (gearApply.Disabled || !int.TryParse(gearBudget.Text, out int budget)) return;
            apply(gear, budget);
            CloseDialog();
        }), 17, true);

        sockets.Clear();
        AddSocket("link", "通知経路", 127);
        AddSocket("link/channel", "受信設定", 187);
        AddSocket("map", "移動", 259);
        AddSocket("trim", "外観", 331);
        AddSocket("trim/badge", "紋様", 391);
        ArenaControls(arena, kits,
            i => { gear = ArenaGear.Preset(gear, i); Update(); },
            () => { gear = FieldGear.Swap(gear, "arena", "none"); Update(); });
        AddSocket("arena", "端末", 173);
        AddSocket("arena/deck", "デッキ", 216);
        AddSocket("arena/deck/charm", "チャーム", 259);
        AddSocket("arena/cell", "セル", 302);
        AddSocket("arena/vest", "ベスト", 345);
        AddSocket("arena/mind", "思考チップ", 388);
        CargoControls(cargo, packs,
            i => { gear = CargoGear.Preset(gear, i); Update(); },
            () => { gear = FieldGear.Swap(gear, "pack", "none"); Update(); },
            () => PreviewLoadout(type.ShapeId, team.Color, gear));
        AddSocket("pack", "収納", 173);
        AddSocket("pack/roll", "寝具など", 221);
        AddSocket("pack/supply", "補給品", 269);
        AddSocket("pack/cover", "カバー", 317);

        void AddSocket(string key, string title, int y)
        {
            string[] path = key.Split('/');
            string[] options = ["none", .. FieldGear.Parts.Where(part => part.Slot == path[^1]).Select(part => part.Id)];
            var pane = path[0] switch { "arena" => arena, "pack" => cargo, _ => common };
            int indent = (path.Length - 1) * (pane == common ? 26 : 18);
            int h = pane == arena ? 37 : pane == cargo ? 40 : 44;
            if (indent > 0)
            {
                int x = 30 + indent - (pane == common ? 18 : 13);
                Rect(pane, x, y - 6, 2, h / 2 + 7, Line);
                Rect(pane, x, y + h / 2, 9, 2, Line);
            }
            Text(pane, title, 30 + indent, y, 113, h, 16, indent > 0 ? Muted : White, Bold);
            Func<string, string> partName = path[0] switch
            {
                "arena" => ArenaGear.Name,
                "pack" => CargoGear.Name,
                _ => PartName
            };
            var choices = options.Select(code => code == "none" ? "なし" :
                $"{partName(code)}     +{FieldGear.Spec(code).Price} 点");
            var b = sockets[key] = Option(pane, 157 + indent, y, 294 - indent, h, choices, 0);
            rows.Add((path, options, b));
            b.ItemSelected += n =>
            {
                if (b.Disabled) return;
                gear = FieldGear.Swap(gear, key, options[(int)n]);
                Update();
            };
            if (pane == arena) GearTips(b, key, options, gearArenaHint, partName, ArenaGear.Description);
            if (pane == cargo) GearTips(b, key, options, gearCargoHint, partName, CargoGear.Description);
        }
        gearBudget.TextChanged += _ => Update();
        void Update()
        {
            foreach (var (path, options, choice) in rows)
            {
                GearNode? parent = gear;
                for (int i = 0; i < path.Length - 1; i++) parent = parent?.At(path[i]);
                choice.Disabled = parent == null || !FieldGear.Spec(parent.Part).Sockets.Contains(path[^1]);
                choice.Select(Array.IndexOf(options, parent?.At(path[^1])?.Part ?? "none"));
            }
            RefreshArenaGear(gear, kits);
            RefreshCargoGear(gear, packs);
            var link = gear.At("link");
            string receive = link?.At("channel") == null ? "新しい課題は届きません。" :
                link.Part == "courier" ? "伝令は通常の遅延に 1.2 秒を加えます。" : "公開課題の通知を受け取ります。";
            state.Text = receive + "\n" + (gear.At("map") == null ? "地図がないため待機します。" : "受信済みの課題から行き先を選びます。");
            int cost = FieldGear.Cost(gear);
            int delta = cost - originalCost;
            gearDelta.Text = FormattableString.Invariant($"装備差額  {delta:+0;-0;0} 点");
            Tint(gearDelta, delta == 0 ? Muted : delta > 0 ? Gold : Mint);
            parts.Text = $"+{cost} 点";
            gearTotal.Text = $"{price + cost} 点";
            int total = others + price + cost;
            spent.Text = $"陣営合計     {total} 点";
            bool valid = int.TryParse(gearBudget.Text, out int limit) && limit is >= 0 and <= FieldGear.MaxBudget;
            bool excess = total > limit;
            gearBalance.Text = !valid ? "0 〜 1000000 の整数で指定します" :
                excess ? $"{total - limit} 点超過" : $"残り   {limit - total} 点";
            budgetHelp.Text = !setupBudget ? "予算は「陣営」タブで変更します。" :
                valid && excess && total <= FieldGear.MaxBudget ? $"予算を {total} 点にすると適用できます。" :
                "陣営全体で本体と装備を合算します。";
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

    private static (OptionButton Preset, Button Remove, Label Hint, Label Stats) GearSetControls(
        Control pane, string title, GearNode[] sets, Func<int, string> name, Action<int> equip, Action remove, int hintY)
    {
        Text(pane, "推奨一式", 30, 117, 82, 40, 16, Mint, Bold);
        var labels = sets.Select((set, i) => $"{name(i)}    {FieldGear.Cost(set)} 点");
        var preset = Option(pane, 112, 117, 237, 40, labels.Prepend("一式を選択"), 0);
        preset.SetItemDisabled(0, true);
        preset.TooltipText = $"{title}の装備だけを入れ替えます。";
        preset.ItemSelected += index =>
        {
            if (index > 0) equip((int)index - 1);
        };
        var clear = Button(pane, "一式を外す", 357, 117, 94, 40, remove, 14,
            tooltip: $"{title}の装備だけをすべて外します。");
        Rect(pane, 30, 164, 421, 1, Line);
        var hint = Text(pane, "", 30, hintY, 421, 44, 14, Muted);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.MaxLinesVisible = 2;
        Card(pane, 30, 469, 421, 54, Tile);
        var stats = Text(pane, "", 40, 469, 401, 54, 14, Mint, Bold);
        return (preset, clear, hint, stats);
    }

    private static void GearTips(OptionButton slot, string key, string[] options, Label hint,
        Func<string, string> name, Func<string, string> description)
    {
        string empty = key switch
        {
            "arena" => "端末を外すと模擬戦の装備もすべて外れます。",
            "arena/deck" => "内蔵デッキを使います。チャームは外れます。",
            "arena/deck/charm" => "札にチャームの効果は付きません。",
            "arena/mind" => "標準の方針では、先頭の札を繰り返し使います。",
            "pack" => "収納を外すと、中の携行品もすべて外れます。",
            _ => "この枠の性能と費用は加算されません。"
        };
        var popup = slot.GetPopup();
        popup.SetItemTooltip(0, empty);
        for (int i = 1; i < options.Length; i++)
            popup.SetItemTooltip(i, description(options[i]));
        void Explain()
        {
            if (slot.Disabled)
                hint.Text = key switch
                {
                    "arena/deck/charm" => "先にデッキを取り付けます。",
                    "pack/roll" or "pack/supply" or "pack/cover" => "先に収納を取り付けます。",
                    _ => "先に端末を取り付けます。"
                };
            else if (slot.Selected <= 0) hint.Text = empty;
            else hint.Text = $"{name(options[slot.Selected])}    {popup.GetItemTooltip(slot.Selected)}";
        }
        slot.MouseEntered += Explain;
        slot.ItemSelected += _ => Explain();
    }

    private static void RefreshGearSet(string title, GearNode? kit, GearNode[] sets,
        Button tab, OptionButton preset, Button remove)
    {
        tab.Text = kit == null ? title : $"{title}  +{FieldGear.Cost(kit)} 点";
        remove.Disabled = kit == null;
        preset.SetItemText(0, kit == null ? "一式を選択" : "個別設定");
        preset.Select(Array.FindIndex(sets, set => SameGear(kit, set)) + 1);
    }

    // A reopened MOD may use a different child order from the equivalent preset.
    private static bool SameGear(GearNode? current, GearNode preset) =>
        current != null && current.Part == preset.Part && current.Children.Length == preset.Children.Length &&
        preset.Children.All(child => SameGear(current.At(FieldGear.Spec(child.Part).Slot), child));
}
