using Godot;
using Parallax.Core.Operations;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class OperationDesk
{
    private static readonly Color Slate = new("0b1722ef"), Plate = new("162837"), Edge = new("314756");
    private static readonly Color Frost = new("f1f6f9"), Dim = new("afc3d3"), Sky = new("70e4ed"), Coral = new("ff9479"), Sand = new("f8cf7f");
    private static readonly int[] Speeds = [1, 2, 4, 8];
    private static readonly Color[] TeamColors = [Sky, Coral];
    private readonly Button[] rates = new Button[4], tabs = new Button[4];
    private readonly Label[] strengths = new Label[2], fields = new Label[5];
    private readonly ColorRect[] meters = new ColorRect[2];
    private Label phaseText = null!, objective = null!, clock = null!, cameraText = null!, incident = null!, message = null!;
    private Panel inspector = null!, toast = null!, activity = null!, end = null!;
    private Label endTitle = null!, endReason = null!;
    private Button pause = null!, track = null!, sound = null!;
    private HSlider timeline = null!;
    private bool scrubbing;

    private static Button KeyButton(Node parent, string name, int x, int y, int w, int h, Action? press = null,
        string tip = "", int size = 15, bool active = false)
    {
        var b = Button(parent, name, x, y, w, h, press ?? (() => { }), size, tooltip: tip);
        Skin(b, active);
        return b;
    }

    private static void Skin(Button button, bool active)
    {
        Color bg = active ? Sky : Plate;
        Color fg = active ? Slate : Frost;
        button.AddThemeStyleboxOverride("normal", Style(bg, active ? Sky : Edge, 4));
        button.AddThemeStyleboxOverride("hover", Style(bg.Lightened(.12f), Sky, 4));
        button.AddThemeStyleboxOverride("pressed", Style(bg.Darkened(.18f), Sky, 4));
        foreach (var suffix in new[] { "", "_hover", "_pressed" }) button.AddThemeColorOverride("font" + suffix + "_color", fg);
    }

    private static void Highlight(Button[] buttons, int selectedIndex)
    {
        for (int i = 0; i < buttons.Length; ++i) Skin(buttons[i], i == selectedIndex);
    }

    private static Panel Bar(Control parent, int x, int y, int w, int h)
    {
        var p = Card(parent, x, y, w, h, Slate, Edge, 7);
        p.MouseFilter = MouseFilterEnum.Stop;
        return p;
    }

    private void BuildHud()
    {
        var banner = Bar(hud, 18, 16, 1404, 72);
        Rect(banner, 16, 16, 4, 40, Sky);
        Text(banner, "PARALLAX", 32, 9, 134, 32, 22, Frost, Bold);
        Text(banner, "FRONT", 169, 9, 90, 32, 22, Sky, Bold);
        Text(banner, "統合作戦    /    OPERATION  07", 33, 39, 212, 23, 13, Dim, Bold);
        Rect(banner, 264, 16, 1, 40, Edge);
        phaseText = Text(banner, "", 284, 9, 268, 30, 19, Frost, Bold);
        objective = Text(banner, "", 284, 39, 268, 24, 14, Sand);
        for (int i = 0; i < 2; i++)
        {
            int x = 564 + 195 * i;
            Text(banner, i == 0 ? "A  攻撃" : "B  防衛", x, 11, 73, 31, 16, TeamColors[i], Bold);
            strengths[i] = Text(banner, "", x + 70, 10, 100, 33, 17, Frost, Mono, Right);
            Rect(banner, x, 48, 170, 5, Edge);
            meters[i] = Rect(banner, x, 48, 170, 5, TeamColors[i]);
            strengths[i].TooltipText = "行動可能なユニット / 表示中の総数";
            strengths[i].MouseFilter = MouseFilterEnum.Stop;
        }
        KeyButton(banner, "初期編成", 964, 16, 108, 40, Edit, "編成や装備を変更して新しい試合を開始");
        KeyButton(banner, "方針", 1080, 16, 82, 40, Policies, "次の時点から方針を変更");
        KeyButton(banner, "記録", 1170, 16, 86, 40, Records, "試合の保存・再生");
        KeyButton(banner, "メニュー", 1264, 16, 124, 40, () => leave(), "旧モードの選択に戻る   Esc");
        var belt = Bar(hud, 18, 816, 1404, 66);
        pause = KeyButton(belt, "一時停止", 12, 12, 99, 42, Toggle, "再生 / 一時停止   Space", 16, true);
        KeyButton(belt, "‹", 119, 12, 42, 42, () => Jump(Game.Tick - 1), "0.1 秒戻る   ←", 23);
        KeyButton(belt, "›", 165, 12, 42, 42, () => Jump(Game.Tick + 1), "0.1 秒進む   →", 23);
        for (int i = 0; i < Speeds.Length; i++)
        {
            int multiplier = Speeds[i];
            rates[i] = KeyButton(belt, $"×{multiplier}", 221 + 51 * i, 12, 47, 42, () => ChangeSpeed(multiplier));
        }
        clock = Text(belt, "", 432, 14, 183, 38, 16, Frost, Mono, Center);
        timeline = Add(belt, new HSlider { MinValue = 0, MaxValue = 9000, Step = 1,
            Scrollable = false, FocusMode = FocusModeEnum.None, TooltipText = "ドラッグで時刻を指定" }, 623, 16, 426, 34);
        timeline.AddThemeStyleboxOverride("slider", Style(Edge, Edge, 3));
        timeline.AddThemeStyleboxOverride("grabber_area", Style(Sky, Sky, 3));
        timeline.DragStarted += () => { scrubbing = true; seekEncounter = false; seekTo = -1; Running = false; };
        timeline.DragEnded += _ => { scrubbing = false; Jump((int)timeline.Value); };
        timeline.ValueChanged += v => { if (scrubbing) SetClock((int)v); };
        string[] names = ["全体", "攻撃", "防衛", "個体"];
        for (int i = 0; i < names.Length; i++)
        {
            int scope = i - 1;
            tabs[i] = KeyButton(belt, names[i], 1076 + 80 * i, 12, 75, 42,
                () => Audience(scope), names[i] + "視点の情報だけを表示");
        }

        var tools = Bar(hud, 18, 756, 464, 50);
        KeyButton(tools, "部隊一覧", 8, 7, 96, 36, Roster, "ユニット検索   Tab", 14);
        KeyButton(tools, "俯瞰", 110, 7, 70, 36, () => Stage.Overview(), "全景   O", 14);
        KeyButton(tools, "地上", 186, 7, 70, 36, () => Stage.Skim(), "地上すれすれ   G", 14);
        KeyButton(tools, "交戦へ", 262, 7, 84, 36, GoToIncident, "直近の交戦を追う。全体視点では次の交戦まで早送り", 14);
        KeyButton(tools, "非表示  H", 352, 7, 104, 36, () => ShowHud(false), "H で再表示", 14);
        var camera = Bar(hud, 958, 756, 464, 50);
        cameraText = Text(camera, "", 15, 6, 342, 38, 15, Frost, Bold);
        sound = KeyButton(camera, "音あり", 365, 7, 90, 36, () =>
        {
            Stage.Muted = !Stage.Muted;
            sound.Text = Stage.Muted ? "消音中" : "音あり";
        }, "音声の切替", 14);
        var tips = Bar(hud, 492, 756, 456, 50);
        Text(tips, "右ドラッグ  見回す   /   WASD  移動   /   Q・E  上下", 6, 6, 444, 38, 15, Dim, Bold, Center);

        inspector = Bar(hud, 18, 550, 328, 196);
        fields[0] = Text(inspector, "", 14, 7, 257, 36, 18, Sky, Bold);
        KeyButton(inspector, "×", 282, 7, 36, 31, () => Select(-1, false), "選択を解除", 18);
        Rect(inspector, 14, 45, 298, 1, Edge);
        for (int i = 1; i <= 4; i++) fields[i] = Text(inspector, "", 14, 49 + 24 * (i - 1), 300, 24,
            14, i == 1 ? Frost : Dim, i == 1 ? Bold : Normal);
        KeyButton(inspector, "‹", 12, 152, 43, 33, () => Cycle(-1), "前のユニット   PgUp", 20);
        track = KeyButton(inspector, "追従", 61, 152, 105, 33, Follow, "追従の切替   F", 14);
        KeyButton(inspector, "詳細", 172, 152, 87, 33, Details, "個体の状態・装備・認識", 14);
        KeyButton(inspector, "›", 265, 152, 51, 33, () => Cycle(1), "次のユニット   PgDn", 20);
        activity = Bar(hud, 1070, 691, 352, 55);
        incident = Text(activity, "", 15, 6, 322, 43, 15, Sand, Bold, Center);
        end = Bar(hud, 464, 118, 512, 96);
        endTitle = Text(end, "", 12, 8, 488, 45, 26, Frost, Bold, Center);
        endReason = Text(end, "", 12, 50, 488, 36, 16, Dim, Bold, Center);
        toast = Bar(hud, 382, 680, 676, 58);
        message = Text(toast, "", 14, 6, 648, 46, 16, Sky, Bold, Center);
        toast.Visible = false;
    }

    private void CameraLabel()
    {
        int following = Stage.Following;
        string subject = following >= 0 && following == selected ? "追従" : "自由カメラ";
        if (Stage.Skimming) subject = "地上視点";
        cameraText.Text = $"{subject}     地上高  {Stage.Altitude:0.0} m     /     {view.Units.Length:N0} 体";
        if (inspector.Visible) track.Text = following == selected ? "追従を解除" : "追従";
    }

    private static string Elapsed(int tick) => $"{tick / 600:00}:{tick / 10 % 60:00}.{tick % 10}";
    private void SetClock(int tick)
    {
        int seconds = Game.Scenario.Seconds;
        clock.Text = $"{Elapsed(tick)} / {seconds / 60:00}:{seconds % 60:00}";
    }

    private static string Status(Activity mode) => mode switch
    {
        Activity.Move => "移動", Activity.Engage => "交戦", Activity.Rescue => "救助", Activity.Supply => "補給",
        Activity.Home => "帰還済み", Activity.Disabled => "行動不能", Activity.Lost => "喪失",
        Activity.Return => "帰還中", _ => "待機"
    };

    private void RefreshHud()
    {
        if (!scrubbing)
        {
            timeline.SetValueNoSignal(view.Tick);
            SetClock(view.Tick);
        }
        pause.Text = seekTo >= 0 ? "移動を中止" : view.Phase == Phase.End ? "最初から" : playing ? "一時停止" : "再生";
        end.Visible = view.Winner >= 0;
        if (end.Visible)
        {
            endTitle.Text = view.Winner == 0 ? "攻撃側の勝利" : "防衛側の勝利";
            Tint(endTitle, TeamColors[view.Winner]);
            endReason.Text = view.Winner == 0 ? "目標を破壊し、生存者全員が帰還" :
                view.Alive == 0 ? "攻撃側の生存者なし" : "攻撃側の任務未達";
        }
        phaseText.Text = view.Phase switch
        {
            Phase.Advance => "01    拠点へ移動", Phase.Contest => "02    拠点争奪",
            Phase.Return => "03    目標破壊・帰還", _ => "作戦終了"
        };
        objective.Text = seekEncounter ? "次の交戦まで早送り中" : seekTo >= 0 ? $"移動中   {Elapsed(view.Tick)}  →  {Elapsed(seekTo)}" :
            audience == 2 ? "個体の受信情報を表示" :
            view.Phase is Phase.Return or Phase.End ? view.Home < 0 ? "帰還状況は非公開" : $"攻撃側の帰還   {view.Home:N0} / {view.Alive:N0} 人" :
            $"連続確保   {Math.Max(0, view.Hold) * .1:0.0} / {Game.Scenario.HoldSeconds} 秒";
        Span<int> totals = stackalloc int[2], active = stackalloc int[2];
        totals.Clear();
        active.Clear();
        inspector.Visible = false;
        foreach (var u in view.Units)
        {
            int team = u.Entry.Team;
            totals[team]++;
            if (u.State.Mode is not (Activity.Disabled or Activity.Lost or Activity.Home)) active[team]++;
            if (u.Index != selected) continue;
            inspector.Visible = true;
            Tint(fields[0], TeamColors[team]);
            fields[0].Text = $"{Short(u.Entry.Id, 10)}   {Catalog.Bodies[(int)u.Entry.Kind].Name}";
            var s = u.State;
            fields[1].Text = $"{Status(s.Mode)}     耐久 {s.Hp}     速度 {s.Pose.Speed:0.0} m/s";
            fields[2].Text = $"残弾 {s.Ammo}     医療品 {s.Medicine}     予備 {s.Reserve}";
            fields[3].Text = $"人員 {s.Crew}     収容 {s.Passengers}     帰還 {s.Returned}";
            fields[4].Text = s.Received <= 0 ? "情報を受信していません" :
                $"直近の受信   {Elapsed(s.Received)}    /    {(view.Tick - s.Received) * .1:0.0} 秒前";
        }
        for (int i = 0; i < 2; i++)
        {
            strengths[i].Text = totals[i] == 0 ? "—" : $"{active[i]}/{totals[i]}";
            meters[i].Size = new(totals[i] == 0 ? 0 : 170f * active[i] / totals[i], 5);
        }
        int hits = 0, pickups = 0, disabled = 0;
        foreach (var e in view.Events)
        {
            if (e.Kind == "impact") hits++;
            if (e.Kind == "pickup") pickups++;
            if (e.Kind == "disable") disabled++;
        }
        activity.Visible = hits + disabled + pickups > 0;
        incident.Text = $"3秒間    被弾 {hits}    停止 {disabled}    救助 {pickups}";
        CameraLabel();
    }

    private void GoToIncident()
    {
        for (int i = view.Events.Length - 1; i >= 0; i--)
        {
            var e = view.Events[i];
            if (e.Kind != "impact") continue;
            foreach (var u in view.Units)
                if (u.Index == e.Actor || u.Index == e.Other) { Select(u.Index, true); return; }
        }
        if (audience != -1) { Notify("全体視点に切り替えると、両陣営の交戦を追えます。"); return; }
        if (view.Winner >= 0) { Notify("試合が終了しました。再生位置を戻してください。"); return; }
        if (seekTo >= 0) return;
        resumeEncounter = playing;
        Running = false;
        seekEncounter = true;
        seekTo = Game.Scenario.Seconds * 10;
    }

    private void Notify(string text)
    {
        toast.Visible = true;
        message.Text = Short(text, 41);
        toastTime = 4;
    }
}
