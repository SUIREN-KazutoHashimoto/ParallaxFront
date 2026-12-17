using Godot;
using Parallax.Core.Operations;
using static Godot.HorizontalAlignment;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class OperationEditor
{
    private const int PageSize = 13;
    private readonly record struct ListRow(Kind Kind, int Actor, int Count, int Cost);
    private readonly List<ListRow> rows = [];
    private readonly HashSet<Kind> expanded = [];
    private readonly Button[] teams = new Button[2];
    private Control rosterPanel = null!, details = null!;
    private LineEdit search = null!, deltaX = null!, deltaZ = null!;
    private Label pageInfo = null!, matchCount = null!;
    private Button older = null!, newer = null!;
    private int page;
    private bool bulk;

    private void BuildList(Node p)
    {
        for (int i = 0; i < 2; i++)
        {
            int team = i;
            teams[i] = KeyPad(p, SideName[i], 16 + i * 180, 15, 172, 37, () =>
            {
                if (team == Current.Team) return;
                expanded.Clear();
                ShowRow(Array.FindIndex(draft.Roster, x => x.Team == team));
            });
        }
        search = Field(p, 16, 60, 282, "", 48);
        search.PlaceholderText = "ID・種類・装備を検索";
        search.Alignment = Left;
        search.AddThemeFontOverride("font", Normal);
        search.AddThemeFontSizeOverride("font_size", 15);
        search.TextChanged += _ => FilterChanged();
        KeyPad(p, "消去", 306, 60, 62, 40, () => { search.Text = ""; FilterChanged(); }, fontSize: 14);
        matchCount = Text(p, "", 17, 104, 196, 25, 14, Subtle);
        KeyPad(p, "すべて閉じる", 242, 104, 126, 25, () => { expanded.Clear(); Fill(false); }, fontSize: 13);
        rosterPanel = Add(p, new Control(), 16, 136, 352, 426);
        older = KeyPad(p, "前へ", 16, 570, 90, 33, () => PaintPage(page - 1));
        newer = KeyPad(p, "次へ", 278, 570, 90, 33, () => PaintPage(page + 1));
        pageInfo = Text(p, "", 106, 570, 172, 33, 15, Paper, Mono, Center);
        Rect(p, 16, 614, 352, 1, Edge);
        var kind = Options(p, 16, 628, 195, Catalog.Bodies.Select(b => b.Name), 0, _ => { });
        var count = Field(p, 219, 628, 58, "1", 4);
        KeyPad(p, "追加", 285, 628, 83, 40, () => Guard(() =>
        {
            var s = Formation.Add(draft, Current.Team, (Kind)kind.Selected, Number(count, "追加数"));
            expanded.Clear();
            Change(s, draft.Roster.Length, $"{s.Roster.Length - draft.Roster.Length} 体を追加しました。");
        }), help: "指定数のユニットを空いている場所に追加します。");
    }

    private void FilterChanged()
    {
        // An edited filter can change a batch from a few entries to an entire team.
        // Explicitly require reselecting the batch before a destructive edit.
        bulk = false;
        Fill(false, true);
        Detail();
    }

    private void ShowRow(int focus)
    {
        index = focus;
        bulk = false;
        mountId = null;
        edit = EditMode.Replace;
        family = "";
        if (previewed?.Kind != Current.Kind)
        {
            deltaX.Text = deltaZ.Text = BodyOf(Current).Domain switch
            {
                Domain.Air => "25", Domain.Sea or Domain.Sub => "50",
                _ => Current.Kind == Kind.Infantry ? "5" : "10"
            };
        }
        if (!Matches(Current)) search.Text = "";
        Fill(true);
        Totals();
        Detail();
        DrawMounts();
    }

    private bool Matches(Entry unit)
    {
        string query = search.Text.Trim();
        if (query.Length == 0) return true;
        bool Has(string value) => value.Contains(query, StringComparison.OrdinalIgnoreCase);
        bool Find(Mount[] list) => list.Any(m => Has(Catalog.Get(m.Part).Name) || Has(m.Part) || Find(m.Children));
        return Has(unit.Id) || Has(BodyOf(unit).Name) || Has(DisplayName(unit)) || Has(unit.Kind.ToString()) || Find(unit.Gear);
    }

    // Only instantiate the visible page. Searching across thousands of units never creates a hidden row per result.
    private void Fill(bool locate, bool autoExpand = false)
    {
        if (locate) expanded.Add(Current.Kind);
        rows.Clear();
        int total = 0, found = 0, anchor = 0;
        for (int team = 0; team < 2; team++)
        {
            var key = teams[team];
            key.Text = $"{SideName[team]}   {draft.Roster.Count(e => e.Team == team):N0}";
            key.AddThemeStyleboxOverride("normal", Style(Black, team == Current.Team ? Side[team] : Edge));
            key.AddThemeColorOverride("font_color", team == Current.Team ? Side[team] : Subtle);
        }
        var groups = Enumerable.Range(0, draft.Roster.Length)
            .Where(i => draft.Roster[i].Team == Current.Team && Matches(draft.Roster[i]))
            .GroupBy(i => draft.Roster[i].Kind).OrderBy(g => g.Key).ToArray();
        if (autoExpand && groups.Length == 1 && groups[0].Count() == 1 && search.Text.Length > 0)
            expanded.Add(groups[0].Key);
        foreach (var group in groups)
        {
            int start = rows.Count;
            rows.Add(default);
            int subtotal = 0;
            foreach (var i in group)
            {
                var entry = draft.Roster[i];
                int cost = ProfileOf(group.Key, entry.Gear).Cost;
                if (i == index) anchor = rows.Count;
                if (expanded.Contains(group.Key))
                    rows.Add(new(group.Key, i, 1, cost));
                subtotal += cost;
                found++;
            }
            rows[start] = new(group.Key, -1, group.Count(), subtotal);
            total += subtotal;
        }
        matchCount.Text = $"{found:N0} 体   /   {total:N0} pt";
        PaintPage(locate ? anchor / PageSize : 0);
    }

    private void PaintPage(int requested)
    {
        int pages = Math.Max(1, (rows.Count + PageSize - 1) / PageSize);
        page = Math.Clamp(requested, 0, pages - 1);
        older.Disabled = page == 0;
        newer.Disabled = page == pages - 1;
        pageInfo.Text = $"{page + 1}  /  {pages}";
        ClearRows(rosterPanel);
        if (rows.Count == 0) Text(rosterPanel, "該当するユニットがありません。", 8, 15, 336, 48, 16, Subtle);
        int y = 0;
        foreach (var row in rows.Skip(page * PageSize).Take(PageSize))
        {
            bool header = row.Actor < 0;
            string name = header ? Catalog.Bodies[(int)row.Kind].Name : DisplayName(draft.Roster[row.Actor]);
            string id = header ? "" : draft.Roster[row.Actor].Id;
            bool open = expanded.Contains(row.Kind);
            var b = KeyPad(rosterPanel, "", 0, y, 352, 30, () =>
            {
                if (header)
                {
                    if (!expanded.Remove(row.Kind)) expanded.Add(row.Kind);
                    Fill(false);
                    PaintPage(rows.FindIndex(r => r.Kind == row.Kind && r.Actor < 0) / PageSize);
                }
                else ShowRow(row.Actor);
            }, row.Actor == index ? Accent : null, help: header ? "種類ごとの内訳を開閉" : id + "   " + name);
            if (!header && row.Actor != index) b.AddThemeStyleboxOverride("normal", Style(Black));
            var color = row.Actor == index ? Black : header ? Accent : Paper;
            Text(b, header ? $"{(open ? "−" : "+")}  {name}    {row.Count:N0}" : $"{Short(id, 11)}     {name}",
                header ? 8 : 24, 0, header ? 244 : 227, 30, 14, color, header ? Bold : Normal);
            Text(b, row.Cost.ToString("N0"), 256, 0, 85, 30, 14, color, Mono, Right);
            y += 33;
        }
    }

    private void BuildDetail(Node p)
    {
        CreatePreview(p);
        details = Add(p, new Control { MouseFilter = MouseFilterEnum.Ignore }, 0, 0, 480, 682);
        Rect(p, 17, 434, 446, 1, Edge);
        Text(p, "配置の移動量（m）", 18, 554, 170, 34, 15, Subtle);
        Text(p, "X", 200, 554, 27, 34, 16, Subtle, Mono);
        deltaX = Field(p, 226, 552, 83, "5", 5);
        Text(p, "Z", 333, 554, 27, 34, 16, Subtle, Mono);
        deltaZ = Field(p, 360, 552, 103, "5", 5);
        foreach (var copy in new[] { false, true })
        {
            KeyPad(p, copy ? "複製" : "移動", copy ? 172 : 17, 610, 138, 44, () => Guard(() =>
            {
                int x = Number(deltaX, "移動量 X"), z = Number(deltaZ, "移動量 Z");
                int[] selection = Selection();
                Scenario changed = copy ? Formation.Copy(draft, selection, x, z) : Formation.Move(draft, selection, x, z);
                Change(changed, copy ? draft.Roster.Length : index,
                    $"{selection.Length} 体を{(copy ? "複製" : "移動")}しました。");
            }));
        }
        KeyPad(p, "編成から削除", 327, 610, 136, 44, () => Guard(() =>
        {
            var selection = Selection().ToHashSet();
            var keep = draft.Roster.Where((_, i) => !selection.Contains(i)).ToArray();
            int at = Array.FindIndex(keep, e => e.Team == Current.Team);
            if (at < 0) throw new ArgumentException("各陣営に最低 1 体が必要です。");
            expanded.Clear();
            Change(draft with { Roster = keep }, at, $"{selection.Count} 体を削除しました。");
        }));
    }

    private int[] Group() => [.. Enumerable.Range(0, draft.Roster.Length)
        .Where(i => draft.Roster[i].Team == Current.Team && draft.Roster[i].Kind == Current.Kind && Matches(draft.Roster[i]))];
    private int[] Selection() => bulk ? Group() : [index];

    private void Detail()
    {
        ClearRows(details);
        var e = Current;
        var stats = ProfileOf(e.Kind, e.Gear);
        Text(details, Short(e.Id, 14), 18, 12, 167, 35, 17, Accent, Mono);
        Text(details, DisplayName(e), 177, 12, 187, 35, 19, Paper, Bold);
        Text(details, $"{stats.Cost:N0} pt", 352, 12, 110, 35, 17, Amber, Mono, Right);
        Preview(e, stats);
        Text(details, $"X  {e.X:0.#}     Z  {e.Z:0.#}", 19, 304, 219, 28, 14, Subtle, Mono);
        string hint = V3
            ? $"出撃 {Operation.Upkeep(e, false) / 1000m:0.###}   /   基地 {Operation.Upkeep(e, true) / 1000m:0.###} pt/秒"
            : "ドラッグで回転   /   ホイールで拡大";
        Text(details, hint, 212, 304, 250, 28, 13, V3 ? Amber : Subtle, align: Right);
        void Stat(int column, int row, string label, string value)
        {
            int x = 18 + column * 153, y = 340 + row * 43;
            Text(details, label, x, y, 57, 36, 14, Subtle);
            Text(details, value, x + 48, y, 89, 36, 16, Paper, Mono, Right);
        }
        Stat(0, 0, "重量", $"{stats.Weight}/{stats.Capacity}");
        Stat(1, 0, "乗員", BodyOf(e).Crew.ToString());
        Stat(2, 0, "空席", stats.Seats.ToString());
        Stat(0, 1, "残弾", stats.Ammo.ToString());
        Stat(1, 1, "救急品", stats.Medicine.ToString());
        Stat(2, 1, "補給品", stats.Reserve.ToString());
        int count = Group().Length;
        if (count == 0) bulk = false;
        Text(details, "操作対象", 18, 446, 100, 37, 16, Subtle);
        KeyPad(details, "選択中の 1 体", 118, 446, 155, 37, () => { bulk = false; Detail(); }, bulk ? null : Accent);
        KeyPad(details, $"同型  {count:N0} 体", 282, 446, 181, 37, () => { bulk = true; Detail(); },
            bulk ? Accent : null, help: "絞り込み結果に含まれる同じ種類と同じ陣営の全員").Disabled = count == 0;
        KeyPad(details, "選択中の装備一式を一括反映", 17, 493, 446, 41, () => Guard(() => Equip(e.Gear, true)),
            help: "選択した 1 体の装備構成を対象全員にコピーします。").Disabled = !bulk;
    }

    private void Equip(Mount[] gear, bool copyToGroup = false)
    {
        int[] actors = copyToGroup ? Group() : [index];
        Entry[] roster = (Entry[])draft.Roster.Clone();
        static Mount[] CloneGear(Mount[] mounts) =>
            [.. mounts.Select(m => m with { Children = CloneGear(m.Children) })];
        foreach (var i in actors) roster[i] = roster[i] with { Gear = copyToGroup ? CloneGear(gear) : gear };
        Change(draft with { Roster = roster }, index, $"{actors.Length} 体の装備を変更しました。");
    }
}
