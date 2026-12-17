using Godot;
using Parallax.Core;
using Parallax.App;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

public partial class Main
{
    private Panel observer = null!, controls = null!, results = null!;
    private readonly Button[] views = new Button[3];
    private readonly Button[] units = new Button[2];
    private Label markerLabel = null!, markerX = null!, positionLabel = null!, belief = null!, motion = null!, reason = null!;
    private Label historyTitle = null!, tickLabel = null!, speedLabel = null!, resultLabel = null!, resultScore = null!;
    private Label resultDetails = null!, matchId = null!, saved = null!, controlsState = null!;
    private Button pause = null!, single = null!, normal = null!, fast = null!, again = null!, playRecord = null!;
    private HSlider timeline = null!;
    private ScrollContainer logScroll = null!;
    private VBoxContainer logRows = null!;
    private string lastLog = "";
    private double previousLogScroll;

    private void BuildObserver()
    {
        var side = observer = Card(root, 1080, 100, 336, 776, Surface, Line);
        Text(side, "観戦情報", 23, 19, 280, 42, 23, White, Bold);
        string[] tabs = ["全体", "陣営", "個体"];
        for (int i = 0; i < tabs.Length; i++)
        {
            var kind = (Perspective)i;
            views[i] = Button(side, tabs[i], 24 + 98 * i, 77, 92, 40, () => View(kind));
        }
        for (int i = 0; i < 2; i++)
        {
            var team = i == 0 ? "A" : "B";
            units[i] = Button(side, "", 24 + 148 * i, 130, 140, 40,
                () => SelectUnit(Active.Scenario.Units.Single(p => p.Team == team).Id), 15);
        }
        var block = Card(side, 24, 190, 288, 82, Ink, Line, 9);
        markerLabel = Text(block, "", 14, 8, 264, 28, 14, Muted, Bold);
        markerX = Text(block, "", 14, 32, 257, 44, 28, Gold, Mono);
        positionLabel = Text(side, "", 24, 284, 288, 33, 16, White, Bold);
        belief = Text(side, "", 24, 321, 288, 59, 15, Muted);
        motion = Text(side, "", 24, 391, 288, 33, 18, Mint, Bold);
        reason = Text(side, "", 24, 426, 290, 30, 14, White);
        Rect(side, 24, 477, 288, 1, Line);
        historyTitle = Text(side, "", 24, 492, 288, 35, 18, White, Bold);
        logScroll = Add(side, new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto
        }, 22, 540, 294, 212);
        logRows = new VBoxContainer { CustomMinimumSize = new(274, 0) };
        logRows.AddThemeConstantOverride("separation", 3);
        logScroll.AddChild(logRows);
    }

    private void RefreshObservation()
    {
        for (int i = 0; i < views.Length; i++) Paint(views[i], (int)perspective == i);
        for (int i = 0; i < units.Length; i++)
        {
            string team = i == 0 ? "A" : "B";
            var p = Active.Scenario.Units.Single(p => p.Team == team);
            units[i].Text = perspective == Perspective.Team ? $"陣営 {team}" :
                $"{Short(p.Id, 7)}   {(p.Layer == Layer.Ground ? "地上" : "航空")}";
            Paint(units[i], selected == p.Id);
            units[i].AddThemeColorOverride("font_color", TeamColor(Active.Content.Palette, team).Lightened(.43f));
        }
        markerLabel.Text = perspective switch
        {
            Perspective.All => "実際の目標位置   /   観戦者専用",
            Perspective.Team => $"陣営 {frame.Units[0].Self.Team} が知る目標位置",
            _ => $"{Short(selected!, 10)} が知る目標位置"
        };
        markerX.Text = $"X {frame.MarkerX}    Z {Active.Scenario.Lane}";
        Tint(markerX, new Color(Active.Content.Palette.Marker).Lightened(.14f));
        var unit = frame.Units.FirstOrDefault(u => u.Self.Id == selected);
        if (unit == null)
        {
            positionLabel.Text = "駒を選択すると詳細を表示";
            belief.Text = motion.Text = reason.Text = "";
        }
        else
        {
            positionLabel.Text = $"{Short(unit.Self.Id, 8)}   /   X {unit.Self.X}    Y {unit.Self.Y}    Z {unit.Self.Z}";
            belief.Text = $"認識中の目標    X {unit.Known.X}\n発生   T{unit.Known.Created:000}     受信   T{unit.Known.Received:000}";
            motion.Text = unit.Mode switch
            {
                Motion.Move => "移動中", Motion.Hold => "待機中", Motion.Boundary => "境界で停止", _ => "開始前"
            };
            reason.Text = unit.Mode switch
            {
                Motion.Move => $"受信した目標 X {unit.Known.X} に向かって移動",
                Motion.Hold => "認識している目標の位置に到着",
                Motion.Boundary => "次の移動先が行動範囲の外",
                _ => "最初の情報を受信済み"
            };
        }
        historyTitle.Text = $"イベント履歴   /   {frame.History.Length:00}";
        string signature = $"{Active.Id}/{perspective}/{selected}/{frame.History.Length}";
        if (lastLog == signature) return;
        lastLog = signature;
        previousLogScroll = logScroll.ScrollVertical;
        foreach (var child in logRows.GetChildren()) { logRows.RemoveChild(child); child.QueueFree(); }
        foreach (var e in frame.History.Reverse())
        {
            var row = new Control { CustomMinimumSize = new(270, 38) };
            logRows.AddChild(row);
            Text(row, $"T{e.Tick:000}", 2, 2, 49, 34, 14, Muted, Mono);
            var tint = frame.Units.FirstOrDefault(u => u.Self.Id == e.UnitId)?.Self.Team;
            Color color = tint == null ? White : TeamColor(Active.Content.Palette, tint).Lightened(.45f);
            Text(row, Describe(e), 59, 2, 214, 34, 14, color, Bold);
        }
        logScroll.ScrollVertical = (int)previousLogScroll;
    }

    private static string Describe(BoardEvent e)
    {
        string unit = Short(e.UnitId ?? "", 6);
        return e.Reason switch
        {
            "start" => "初期配置を確定",
            "marker" => $"目標が X {e.After} に移動",
            "received" => $"{unit}   目標 X {e.After} を受信",
            "toward-known" => $"{unit}   移動開始",
            "at-known" => $"{unit}   到着して待機",
            "boundary" => $"{unit}   境界で停止",
            "point" => $"{unit}   1 点を獲得",
            "score" => "目標得点に到達",
            "time" => "時間切れ",
            _ => "更新"
        };
    }

    private void BuildControls()
    {
        var panel = controls = Card(root, 24, 714, 1040, 162, Surface, Line);
        tickLabel = Text(panel, "", 26, 15, 224, 36, 20, White, Mono);
        controlsState = Text(panel, "", 260, 15, 540, 36, 15, Mint, Bold, Center);
        speedLabel = Text(panel, "", 746, 15, 266, 36, 15, Muted, Mono, Right);
        timeline = Add(panel, new HSlider
        {
            MinValue = 0, Step = 1, TickCount = 11, FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand
        }, 28, 50, 986, 23);
        foreach (var (part, color) in new[] { ("slider", Line), ("grabber_area", Mint), ("grabber_area_highlight", White) })
        {
            var track = Style(color, null, 3);
            track.ContentMarginTop = track.ContentMarginBottom = 3;
            timeline.AddThemeStyleboxOverride(part, track);
        }
        timeline.ValueChanged += tick => Seek((long)tick);
        pause = Button(panel, "", 25, 88, 173, 49, PauseOrPlay, 17, true, "Space");
        single = Button(panel, "1 tick 送る", 210, 88, 145, 49, Step, 16, tooltip: "停止中に右矢印");
        normal = Button(panel, "1×", 385, 88, 76, 49, () => { Active.SetSpeed(1); Refresh(); }, 18);
        fast = Button(panel, "4×", 470, 88, 76, 49, () => { Active.SetSpeed(4); Refresh(); }, 18);
        Text(panel, "Space   停止 / 再開     →   1 tick     F   追従切替", 564, 91, 446, 42, 15, Muted, Normal, Right);
    }

    private void RefreshControls()
    {
        var game = Active;
        long last = game.IsReplay ? game.LastTick : game.Scenario.Limit;
        timeline.Editable = game.IsReplay;
        timeline.MaxValue = last;
        timeline.SetValueNoSignal(frame.Tick);
        tickLabel.Text = $"TICK {frame.Tick:000} / {last:000}";
        speedLabel.Text = $"{frame.Tick / 10d:00.0} s     {game.Speed}x   /  10 Hz";
        controlsState.Text = game.IsReplay ? "リプレイ   /   バーを動かして時刻を選択" :
            game.Result != null ? "試合終了" : (game.Status == Progress.Paused ? "一時停止   /   " : "自動進行   /   ") + (perspective == Perspective.All ? "全体視点" :
                perspective == Perspective.Team ? "陣営視点" : "個体視点");
        pause.Text = game.Status switch
        {
            Progress.Running => "一時停止", Progress.Finished => game.IsReplay ? "最初から再生" : "結果を表示",
            _ => game.IsReplay ? "再生" : "再開"
        };
        single.Disabled = game.Status != Progress.Paused;
        Paint(normal, game.Speed == 1);
        Paint(fast, game.Speed == 4);
    }

    private void BuildResults()
    {
        results = Card(root, 195, 185, 700, 432, new("191f1cfa"), Line, 6);
        results.Name = "ResultsPanel";
        results.MouseFilter = Control.MouseFilterEnum.Stop;
        Text(results, "M A T C H    R E S U L T", 36, 24, 628, 33, 15, Mint, Bold, Center);
        resultLabel = Text(results, "", 25, 61, 650, 68, 39, White, Bold, Center);
        resultScore = Text(results, "", 25, 132, 650, 55, 29, White, Mono, Center);
        resultDetails = Text(results, "", 25, 192, 650, 33, 17, White, Bold, Center);
        matchId = Text(results, "", 25, 231, 650, 28, 14, Muted, Mono, Center);
        saved = Text(results, "", 25, 261, 650, 29, 14, Mint, Bold, Center);
        again = Button(results, "再試行", 32, 311, 199, 52, () => Guard(Start), 16);
        playRecord = Button(results, "リプレイ", 250, 311, 199, 52, () => Guard(() =>
        {
            if (writer != null) RetrySave();
            else if (recording != null) OpenRecord(recording);
        }), 16, true);
        Button(results, "試合の準備へ", 468, 311, 199, 52, Prepare, 16);
        Button(results, "最終盤面を見る", 244, 377, 212, 38, () => { showingResults = false; Refresh(); }, 14);
    }

    private void RefreshResults()
    {
        var result = frame.Result!;
        resultLabel.Text = result.Winner == null ? "引き分け" : $"陣営 {result.Winner} の勝利";
        Tint(resultLabel, result.Winner == null ? White : TeamColor(Active.Content.Palette, result.Winner).Lightened(.32f));
        resultScore.Text = $"A   {result.Scores.A}    –    {result.Scores.B}   B";
        resultDetails.Text = $"{(result.Reason == "score" ? "目標得点に到達" : "時間切れ")}     /     tick {result.Tick}     /     {result.Tick / 10d:0.0} 秒";
        matchId.Text = $"ID  {Active.Id:N}";
        saved.Text = writer != null ? "保存に失敗しました。新しい保存先で再試行できます" :
            Active.IsReplay ? "記録を照合済み" : "記録を保存しました";
        Tint(saved, writer != null ? Red : Mint);
        playRecord.Text = writer != null ? "保存を再試行" : "リプレイ";
        again.Disabled = Active.IsReplay;
        again.Text = queued == null ? "同じ配置で再試行" : "予約した構成へ";
    }
}
