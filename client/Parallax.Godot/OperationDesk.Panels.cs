using Godot;
using Parallax.Adapters;
using Parallax.Core.Operations;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class OperationDesk
{
    private void Suspend()
    {
        resume = playing;
        seekEncounter = false;
        seekTo = -1;
        Running = false;
        Stage.BlockInput = true;
    }

    private void Edit()
    {
        if (modal != null || editor != null) return;
        Suspend();
        editor = Add(this, new OperationEditor(), 0, 0, 1440, 900);
        hud.Visible = Stage.Visible = false;
        editor.Initialize(Game.Scenario, s => LeaveEditor(s), () => LeaveEditor(null));
    }

    private void LeaveEditor(Scenario? scenario)
    {
        var game = scenario == null ? null : new Operation(scenario);
        editor?.QueueFree();
        editor = null;
        Stage.Visible = hud.Visible = true;
        Stage.BlockInput = false;
        if (game == null) Running = resume;
        else
        {
            Start(game, false);
            Stage.Overview();
            Notify("新しい編成を配置しました。再生で試合を始めます。");
        }
    }

    private Panel Dialog(string title, int width, int height)
    {
        Suspend();
        modal = Add(this, new ColorRect { Color = new Color("030c1680") }, 0, 0, 1440, 900);
        var p = Bar(modal, (1440 - width) / 2, (900 - height) / 2, width, height);
        Rect(p, 24, 22, 4, 32, Sky);
        Text(p, title, 42, 11, width - 142, 54, 23, Frost, Bold);
        KeyButton(p, "閉じる", width - 102, 17, 80, 40, CloseModal, "Esc");
        Rect(p, 24, 72, width - 48, 1, Edge);
        return p;
    }

    private void CloseModal()
    {
        if (modal == null || busy) return;
        modal.QueueFree();
        modal = null;
        Stage.BlockInput = false;
        Running = resume;
    }

    private static void ClearRows(Control rows)
    {
        foreach (var n in rows.GetChildren())
        {
            rows.RemoveChild(n);
            n.QueueFree();
        }
    }

    private void Roster()
    {
        if (!hud.Visible) ShowHud(true);
        var p = Dialog("観戦ユニット", 830, 708);
        var search = Ui.Input(p, 24, 92, 306, 42);
        search.MaxLength = 48;
        search.AddThemeFontOverride("font", Normal);
        search.AddThemeFontSizeOverride("font_size", 16);
        search.PlaceholderText = "ID・種類・状態を検索";
        int page = 0, category = 0;
        const int perPage = 9;
        string[] categories = ["すべて", "歩兵", "車両", "航空", "海上"];
        var filters = new Button[categories.Length];
        var rows = Add(p, new Control(), 24, 182, 782, 437);
        var tally = Text(p, "", 142, 637, 546, 45, 16, Dim, Normal, Center);
        var prev = KeyButton(p, "前のページ", 24, 638, 118, 43);
        var next = KeyButton(p, "次のページ", 688, 638, 118, 43);
        prev.Pressed += () => { page--; Refresh(); };
        next.Pressed += () => { page++; Refresh(); };
        Text(p, "ユニット", 24, 143, 166, 34, 15, Dim, Bold);
        Text(p, "種類", 196, 143, 234, 34, 15, Dim, Bold);
        Text(p, "状態", 454, 143, 109, 34, 15, Dim, Bold);
        Text(p, "耐久", 574, 143, 94, 34, 15, Dim, Bold);
        for (int i = 0; i < categories.Length; ++i)
        {
            int group = i;
            filters[i] = KeyButton(p, categories[i], 346 + 93 * i, 92, 88, 42, () =>
            {
                category = group;
                page = 0;
                Refresh();
            });
        }

        void Refresh()
        {
            Highlight(filters, category);
            ClearRows(rows);
            string term = search.Text.Trim();
            var matches = view.Units.Where(u =>
            {
                var body = Catalog.Bodies[(int)u.Entry.Kind];
                int group = body.Domain switch
                {
                    Domain.Ground => u.Entry.Kind == Kind.Infantry ? 1 : 2,
                    Domain.Air => 3,
                    _ => 4
                };
                return (category == 0 || category == group) && (term.Length == 0 ||
                    u.Entry.Id.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    body.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    Status(u.State.Mode).Contains(term, StringComparison.Ordinal));
            }).ToArray();
            int pages = Math.Max(1, (matches.Length + perPage - 1) / perPage);
            page = Math.Clamp(page, 0, pages - 1);
            tally.Text = $"{matches.Length:N0} 体    /    {page + 1} ・ {pages} ページ";
            prev.Disabled = page == 0;
            next.Disabled = page >= pages - 1;
            int y = 0;
            foreach (var u in matches.Skip(page * perPage).Take(perPage))
            {
                Rect(rows, 0, y, 782, 1, Edge);
                Text(rows, Short(u.Entry.Id, 14), 0, y, 164, 47, 16, TeamColors[u.Entry.Team], Mono);
                Text(rows, Catalog.Bodies[(int)u.Entry.Kind].Name, 172, y, 247, 47, 16, Frost, Bold);
                Text(rows, Status(u.State.Mode), 430, y, 115, 47, 16, Frost);
                Text(rows, u.State.Hp.ToString(), 550, y, 89, 47, 16, Frost, Mono);
                int slot = u.Index;
                bool shown = OpPopulation.Shown(u);
                KeyButton(rows, shown ? "追従" : "状態を見る", 650, y + 5, 132, 38, () =>
                {
                    CloseModal();
                    Select(slot, shown);
                }, u.Entry.Id);
                y += 48;
            }
            if (matches.Length == 0)
                Text(rows, "この視点では該当するユニットがありません。", 0, 120, 782, 48, 17, Dim, Normal, Center);
        }

        search.TextChanged += _ => { page = 0; Refresh(); };
        search.TextSubmitted += _ => search.ReleaseFocus();
        Refresh();
        search.GrabFocus();
    }

    private void Details()
    {
        int index = Array.FindIndex(view.Units, u => u.Index == selected);
        if (index < 0) return;
        var u = view.Units[index];
        var p = Dialog($"{Short(u.Entry.Id, 16)}    /    {Catalog.Bodies[(int)u.Entry.Kind].Name}", 812, 650);
        var s = u.State;
        int x = 24;
        void Row(int line, string title, string value)
        {
            int y = 97 + line * 45;
            Text(p, title, x, y, 142, 34, 15, Dim);
            Text(p, value, x + 142, y, 209, 34, 16, Frost, Bold);
            Rect(p, x, y + 39, 351, 1, Edge);
        }
        Row(0, "行動", Status(s.Mode));
        Row(1, "耐久", s.Hp.ToString());
        Row(2, "移動速度", $"{s.Pose.Speed:0.0} m/s");
        Row(3, "残弾 / 予備", $"{s.Ammo} / {s.Reserve}");
        Row(4, "医療品", s.Medicine.ToString());
        Row(5, "人員 / 収容", $"{s.Crew} / {s.Passengers}");
        Row(6, "帰還 / 喪失", $"{s.Returned} / {s.Dead}");
        Row(7, "発信 / 受信", s.Received > 0 ? $"{Elapsed(s.Notice)} / {Elapsed(s.Received)}" : "未受信");
        Row(8, "帰還指示", s.Withdrawal ? "受信済み" : "未受信");
        Row(9, "最終被弾", s.LastHit > 0 ? Elapsed(s.LastHit) : "記録なし");
        Row(10, "出撃費用", $"{Catalog.Evaluate(u.Entry.Kind, u.Entry.Gear).Cost:N0} pt");

        var stocks = Catalog.Stock(u);
        Text(p, "搭載装備    /    残量・容量", 404, 94, 370, 40, 17, Sky, Bold);
        var list = Add(p, new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }, 404, 146, 384, 440);
        var tree = Add(list, new VBoxContainer(), 0, 0, 348, 440);
        void Display(Mount[] mounts, int depth)
        {
            foreach (var m in mounts)
            {
                var part = Catalog.Get(m.Part);
                var label = Text(tree, (depth == 0 ? "" : new string(' ', 4 * depth) + "└ ") + part.Name +
                    (m.Count > 1 ? $"  ×{m.Count}" : "") +
                    (stocks.TryGetValue(m.Id, out var stock) ? $"    {stock.Remaining}/{stock.Total}" : ""),
                    0, 0, 350, 33, 15, depth == 0 ? Frost : Dim);
                label.TooltipText = $"{m.Id}    {part.Price * m.Count:N0} pt";
                label.MouseFilter = MouseFilterEnum.Stop;
                label.CustomMinimumSize = new Vector2(350, 32);
                Display(m.Children, depth + 1);
            }
        }
        Display(u.Entry.Gear, 0);
    }

    private void Policies()
    {
        var p = Dialog("作戦方針の変更", 654, 308);
        Text(p, "方針は次の時点から有効です。変更すると、以後の予定は破棄されます。", 24, 80, 604, 47, 15, Dim);
        for (int i = 0; i < 2; ++i)
        {
            int team = i, y = 144 + i * 66;
            bool enabled = (audience == -1 || audience == team) && view.Winner < 0;
            Text(p, i == 0 ? "A   攻撃側" : "B   防衛側", 30, y, 130, 45, 18, TeamColors[i], Bold);
            bool support = enabled && Game.Directives.LastOrDefault(d => d.Team == team && d.Tick <= view.Tick + 1)?.Support == true;
            for (int j = 0; j < 2; ++j)
            {
                bool prioritize = j == 1;
                var button = KeyButton(p, prioritize ? "支援優先" : "標準", 164 + j * 236, y, 224, 45, () =>
                {
                    Game.SetPolicy(team, prioritize);
                    CloseModal();
                    Notify("次の時点から方針を切り替えます。");
                }, active: enabled && prioritize == support);
                button.Disabled = !enabled;
            }
        }
    }
}
