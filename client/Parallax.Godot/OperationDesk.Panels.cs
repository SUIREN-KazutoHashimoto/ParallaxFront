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

    private Panel Dialog(string title, int width, int height, bool closable = true)
    {
        Suspend();
        modal = Add(this, new ColorRect { Color = new Color("030c1680") }, 0, 0, 1440, 900);
        var p = Bar(modal, (1440 - width) / 2, (900 - height) / 2, width, height);
        Rect(p, 24, 22, 4, 32, Sky);
        Text(p, title, 42, 11, width - 142, 54, 23, Frost, Bold);
        if (closable) KeyButton(p, "閉じる", width - 102, 17, 80, 40, CloseModal, "Esc");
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
        search.PlaceholderText = view.V3 ? "ID・種類・偵察・帰投などで検索" : "ID・種類・状態を検索";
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
                    Callsign(u).Contains(term, StringComparison.Ordinal) ||
                    Status(u).Contains(term, StringComparison.Ordinal));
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
                Text(rows, Callsign(u), 172, y, 247, 47, 16, Frost, Bold);
                Text(rows, Status(u), 430, y, 115, 47, 16, Frost);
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
        string name = Catalog.Bodies[(int)u.Entry.Kind].Name;
        string title = u.Service.Scout ? $"{Callsign(u)}    /    {name}" : name;
        var p = Dialog($"{Short(u.Entry.Id, 16)}    /    {title}", 970, view.V3 ? 742 : 650);
        var s = u.State;
        int x = 24;
        void Row(int line, string title, string value)
        {
            int y = view.V3 ? 89 + line * 39 : 97 + line * 45;
            Text(p, title, x, y, 142, 34, 15, Dim);
            Text(p, value, x + 142, y, 209, 34, 16, Frost, Bold);
            Rect(p, x, y + (view.V3 ? 36 : 39), 351, 1, Edge);
        }
        Row(0, "行動", Status(u));
        Row(1, "耐久", s.Hp.ToString());
        Row(2, "移動速度", view.V3
            ? $"{s.Pose.Speed * 3.6f:0} km/h   {s.Pose.Speed:0.0} m/s"
            : $"{s.Pose.Speed:0.0} m/s");
        Row(3, "残弾 / 予備", $"{s.Ammo} / {s.Reserve}");
        Row(4, "医療品", s.Medicine.ToString());
        Row(5, "人員 / 収容", $"{s.Crew} / {s.Passengers}");
        Row(6, "帰還 / 喪失", $"{s.Returned} / {s.Dead}");
        Row(7, "発信 / 受信", s.Received > 0 ? $"{Elapsed(s.Notice)} / {Elapsed(s.Received)}" : "未受信");
        Row(8, "帰還指示", s.Withdrawal ? "受信済み" : "未受信");
        Row(9, "最終被弾", s.LastHit > 0 ? Elapsed(s.LastHit) : "記録なし");
        Row(10, "配置費用", $"{Catalog.Evaluate(u.Entry.Kind, u.Entry.Gear).Cost:N0} pt");
        if (view.V3)
        {
            var service = u.Service;
            Row(11, "運用費", $"{service.Rate / 1000m:0.###} pt/秒");
            Row(12, "累計運用費", $"{service.Spent / 1000m:#,0.###} pt");
            Row(13, "出撃回数", $"{service.Sorties} 回");
            Row(14, "活動可能時間", service.Capacity > 0 ? $"{service.Fuel:N0} / {service.Capacity:N0} 秒" : "—");
            Row(15, "偵察報告の受信", service.ReportTick > 0 ? Elapsed(service.ReportTick) : "未受信");
        }

        var stocks = Catalog.Stock(u);
        var states = u.Components.ToDictionary(c => c.MountId, StringComparer.Ordinal);
        Text(p, "搭載装備", 404, 94, 256, 40, 17, Sky, Bold);
        Text(p, "残量 / 容量", 694, 94, 104, 40, 15, Dim, Bold, Right);
        Text(p, "費用", 808, 94, 112, 40, 15, Dim, Bold, Right);
        var list = Add(p, new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }, 404, 141, 542, view.V3 ? 574 : 482);
        var tree = Add(list, new VBoxContainer(), 0, 0, 518, 482);
        void Display(Mount[] mounts, int depth)
        {
            foreach (var m in mounts)
            {
                var part = Catalog.Get(m.Part);
                bool modern = states.TryGetValue(m.Id, out var slot);
                int height = modern ? 56 : 36;
                var row = new Control { CustomMinimumSize = new Vector2(518, height), TooltipText = m.Id };
                tree.AddChild(row);
                int left = 16 * depth;
                string name = (depth > 0 ? "└  " : "") + part.Name + (m.Count > 1 ? $"  ×{m.Count}" : "");
                Text(row, name, left, 0, 282 - left, 29, 16, depth == 0 ? Frost : Dim);
                if (stocks.TryGetValue(m.Id, out var stock))
                    Text(row, $"{stock.Remaining}/{stock.Total}", 285, 0, 109, 29, 15,
                        stock.Remaining == 0 ? Sand : Frost, Mono, Right);
                Text(row, $"{part.Price * m.Count:N0} pt", 398, 0, 118, 29, 15, Dim, Mono, Right);
                if (modern)
                {
                    string receipt = slot.Received > 0 ? "受信  " + Elapsed(slot.Received) : "受信なし";
                    Text(row, slot.Damaged ? "損傷・機能停止" : "損傷なし", left, 27, 132, 26, 14, slot.Damaged ? Coral : Dim);
                    Text(row, receipt, 285, 27, 231, 26, 14, slot.Received > 0 ? Sky : Dim, Normal, Right);
                }
                Rect(row, 0, height - 1, 516, 1, Edge);
                Display(m.Children, depth + 1);
            }
        }
        Display(u.Entry.Gear, 0);
    }

    private IEnumerable<PlannerEntry> VisiblePlans() =>
        Game.Plans.Where(p => p.Tick <= view.Tick && (audience == -1 || audience == p.Team));

    private void Policies()
    {
        if (audience == 2) return;
        var p = Dialog("作戦方針と判断履歴", 998, 716);
        int next = ClipAtDecision(int.MaxValue);
        bool scheduled = next != int.MaxValue;
        bool canEdit = view.Winner < 0 && (audience == -1 || !scheduled);
        string tip = !canEdit ? "現在の視点では判断履歴のみ確認できます。" :
            "手動で変更すると次の時点から有効になり、自動判断と以後の予定を解除します。";
        Text(p, tip, 24, 82, 920, 36, 15, Dim);
        for (int i = 0; i < 2; ++i)
        {
            if (audience != -1 && audience != i) continue;
            int team = i, y = 126 + (audience == -1 ? i : 0) * 54;
            Text(p, i == 0 ? "A   攻撃側" : "B   防衛側", 26, y, 130, 43, 18, TeamColors[i], Bold);
            bool support = Game.Directives.LastOrDefault(d => d.Team == team && d.Tick <= view.Tick + 1)?.Support == true;
            for (int j = 0; j < 2; ++j)
            {
                bool prioritize = j == 1;
                var button = KeyButton(p, prioritize ? "支援優先" : "標準", 164 + j * 168, y, 156, 43, () =>
                {
                    StopPlanner();
                    Game.SetPolicy(team, prioritize);
                    CloseModal();
                    Notify("次の時点から手動で設定した方針に切り替えます。");
                }, active: prioritize == support);
                button.Disabled = !canEdit;
            }
        }
        if (planner != null && audience == -1)
        {
            string upcoming = scheduled ? $"次回  {Elapsed(next)}" : "予定なし";
            Text(p, $"{upcoming}     /     送信済み  {planner.Calls:N0} 回", 559, 126, 413, 43, 16, Sky);
        }
        if (scheduled && audience == -1)
        {
            KeyButton(p, "自動判断を解除", 559, 180, 216, 43, () =>
            {
                StopPlanner();
                CloseModal();
                Notify("自動判断を解除しました。決定済みの方針を維持します。");
            });
        }
        var log = VisiblePlans().Reverse().ToArray();
        Rect(p, 24, 240, 950, 1, Edge);
        Text(p, $"判断履歴   /   {log.Length:N0} 件", 24, 247, 260, 41, 18, Sky, Bold);
        string tokens = $"入力  {log.Sum(i => (long)i.InputTokens):N0}     出力  {log.Sum(i => (long)i.OutputTokens):N0}  トークン";
        Text(p, tokens, 294, 247, 680, 41, 16, Frost, Normal, Right);
        Text(p, "時刻", 24, 290, 100, 33, 15, Dim);
        Text(p, "陣営・処理", 128, 290, 116, 33, 15, Dim);
        Text(p, "接続先・モデル識別子", 249, 290, 230, 33, 15, Dim);
        Text(p, "決定", 487, 290, 146, 33, 15, Dim);
        Text(p, "結果", 638, 290, 140, 33, 15, Dim);
        Text(p, "入力 / 出力", 779, 290, 195, 33, 15, Dim, Normal, Right);
        var rows = Add(p, new Control(), 24, 325, 950, 258);
        const int perPage = 6;
        int page = 0, pages = Math.Max(1, (log.Length + perPage - 1) / perPage);
        Text(p, "配置は歩兵・車両・航空・海上の順です。   0  元の順序     1  反転     2  半周ずらす",
            24, 593, 950, 38, 15, Dim, Normal, Center);
        var tally = Text(p, "", 277, 646, 444, 43, 16, Dim, Normal, Center);
        var prev = KeyButton(p, "前のページ", 24, 646, 140, 43);
        var nextPage = KeyButton(p, "次のページ", 834, 646, 140, 43);
        prev.Pressed += () => { page--; Refresh(); };
        nextPage.Pressed += () => { page++; Refresh(); };
        Refresh();

        void Refresh()
        {
            ClearRows(rows);
            tally.Text = $"{page + 1}   /   {pages} ページ";
            prev.Disabled = page == 0;
            nextPage.Disabled = page == pages - 1;
            if (log.Length == 0) Text(rows, "判断履歴はまだありません。", 0, 98, 950, 48, 17, Dim, Normal, Center);
            int y = 0;
            foreach (var row in log.Skip(page * perPage).Take(perPage))
            {
                Rect(rows, 0, y, 950, 1, Edge);
                string team = (row.Team == 0 ? "A" : "B") + (row.Purpose == "placement" ? "    配置" : "    方針");
                string provider = row.Provider == "openai" ? "OpenAI" : "Ollama";
                string choice = row.Choice switch
                {
                    "support" => "支援優先", "normal" => "標準", "keep" => "維持", _ => Short(row.Choice, 7)
                };
                Text(rows, Elapsed(row.Tick), 0, y, 100, 42, 16, Frost, Mono);
                Text(rows, team, 104, y, 116, 42, 16, TeamColors[row.Team], Bold);
                Text(rows, $"{provider}  {Short(row.ModelId, 12)}", 225, y, 230, 42, 15, Dim, Mono);
                Text(rows, choice, 463, y, 146, 42, 16, Frost);
                Text(rows, ReasonLabel(row.Reason), 614, y, 140, 42, 15, row.Reason == "ok" ? Sky : Sand);
                Text(rows, $"{row.InputTokens:N0} / {row.OutputTokens:N0}", 755, y, 195, 42, 15, Frost, Mono, Right);
                y += 43;
            }
        }
    }
}
