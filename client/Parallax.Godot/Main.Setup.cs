using Godot;
using Parallax.App;
using Parallax.Core;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

public partial class Main
{
    private readonly Label[] score = new Label[2];
    private readonly Label[] teamName = new Label[2];
    private Label clock = null!, phase = null!, boardTitle = null!, boardMode = null!;
    private Button recordsButton = null!, followButton = null!;
    private Panel setupPanel = null!, setupFooter = null!;
    private bool invalidOnSubmit;
    private Label packList = null!, chosenProfile = null!, placementTip = null!, goal = null!;
    private Button standard = null!, sample = null!, startButton = null!;
    private readonly LineEdit[] fields = new LineEdit[2];
    private readonly Button[] setupUnits = new Button[2];

    private void BuildHeader()
    {
        Rect(root, 0, 0, 1440, 80, Surface);
        Rect(root, 0, 79, 1440, 1, Line);
        Add(root, new TextureRect
        {
            Texture = GD.Load<Texture2D>("res://mark.svg"), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
        }, 21, 14, 52, 52);
        Text(root, "PARALLAX", 84, 18, 172, 44, 25, White, Bold);
        Text(root, "FRONT", 238, 18, 125, 44, 25, Mint, Bold);
        for (int i = 0; i < 2; i++)
        {
            var x = i == 0 ? 447 : 894;
            teamName[i] = Text(root, "", x + (i == 0 ? 0 : 56), 18, 90, 44, 17, White, Bold, Center);
            score[i] = Text(root, "0", x + (i == 0 ? 91 : 0), 11, 52, 56, 37, White, Bold, Center);
        }
        Card(root, 615, 13, 210, 54, Ink, Line, 9);
        phase = Text(root, "", 617, 16, 98, 47, 15, Mint, Bold, Center);
        Rect(root, 715, 27, 1, 26, Line);
        clock = Text(root, "", 718, 13, 102, 54, 23, White, Mono, Center);
        Button(root, "MOD 管理", 1132, 19, 128, 42, () => Guard(ShowMods), 15);
        recordsButton = Button(root, "記録を開く", 1272, 19, 144, 42, () => { if (match?.IsReplay == true) Prepare(); else Guard(ShowRecords); }, 15);
    }

    private int stageIndex;
    private Control stage = null!, boardHud = null!;
    private Label cameraReadout = null!, compactStatus = null!;
    private Button skimButton = null!, overviewButton = null!, freeButton = null!;
    private Panel compactBar = null!;
    private bool expanded;

    private void BuildBoard()
    {
        stage = Add(root, new Control(), 24, 100, 1040, 598);
        stageIndex = stage.GetIndex();
        board = Add(stage, new BoardView(), 0, 0, 1040, 598);
        board.Initialize();
        board.Picked += SelectUnit;
        board.Placed += x => { if (selected != null) Place(selected, x); };
        boardHud = Add(stage, new Control { MouseFilter = Control.MouseFilterEnum.Ignore }, 0, 0, 1040, 598);
        var strip = new Color("151b18db");
        Rect(boardHud, 0, 0, 1040, 62, strip);
        Rect(boardHud, 0, 0, 5, 62, Mint);
        boardTitle = Text(boardHud, "", 18, 10, 224, 42, 20, White, Bold);
        boardMode = Text(boardHud, "", 241, 10, 156, 42, 13, Muted, Bold);
        freeButton = Button(boardHud, "自由", 405, 12, 69, 38, board.FreeCamera, 15, tooltip: "WASD  移動    Q / E  上下    Ctrl＋5〜9  視点を保存    5〜9  呼び出し    Shift＋5〜9  滑らかに移動");
        Button(boardHud, "道路", 481, 12, 66, 38, board.Roadside, 15, tooltip: "道路の起点に戻る   R");
        skimButton = Button(boardHud, "地表 G", 554, 12, 77, 38, board.Skim, 15, tooltip: "地表からの高さを保って移動します。Q / E で高さ変更、G で解除");
        overviewButton = Button(boardHud, "俯瞰", 638, 12, 70, 38, board.Overview, 15, tooltip: "マップ全体に戻る   Home");
        followButton = Button(boardHud, "追従", 715, 12, 71, 38, board.Follow, 15, tooltip: "選択した駒に追従   F");
        Button(boardHud, "−", 800, 12, 46, 38, () => board.Zoom(.85f), 19);
        Button(boardHud, "+", 853, 12, 46, 38, () => board.Zoom(1 / .85f), 19);
        Button(boardHud, "拡大  Tab", 910, 12, 115, 38, () => Expand(true), 15);
        Rect(boardHud, 0, 551, 1040, 47, strip);
        Text(boardHud, "WASD  移動    Q / E  上下    右ドラッグ  見回す    Shift  高速    H  表示    M  音    F2  画質", 16, 557, 735, 33, 14, White);
        cameraReadout = Text(boardHud, "", 765, 557, 256, 33, 14, Mint, Mono, Right);
        compactBar = Card(stage, 22, 832, 1396, 48, strip);
        compactStatus = Text(compactBar, "", 16, 3, 654, 42, 16, White, Bold);
        Text(compactBar, "WASD  移動   Q / E  上下   G  地表   F  追従   M 音   H  HUD   Tab  戻る", 710, 3, 656, 42, 15, White, Bold, Right);
        compactBar.Visible = false;
        board.CameraChanged += RefreshCamera;
        GetWindow().FocusExited += board.EndLook;
    }

    private CameraMode? lastMode;

    private void RefreshCamera()
    {
        var mode = board.Rig.Mode;
        if (mode != lastMode)
        {
            Paint(freeButton, mode == CameraMode.Free);
            Paint(skimButton, mode == CameraMode.Surface);
            Paint(overviewButton, mode == CameraMode.Overview);
            Paint(followButton, mode == CameraMode.Follow);
            lastMode = mode;
        }
        cameraReadout.Text = $"HDG {board.Rig.Heading:000}°   AGL {board.Rig.Clearance} m";
        if (expanded)
            compactStatus.Text = $"{phase.Text}   /   T{Active.Tick:000}     A {frame.Scores.A}   –   {frame.Scores.B} B       {cameraReadout.Text}";
    }

    private void FitStage(Rect2 bounds)
    {
        stage.Position = bounds.Position;
        stage.Size = board.Size = bounds.Size;
        compactBar.Position = new Vector2((bounds.Size.X - compactBar.Size.X) * .5f, bounds.Size.Y - 68);
    }

    private void Expand(bool on, bool clean = false)
    {
        GetViewport().GuiReleaseFocus();
        expanded = on;
        board.EndLook();
        board.Clean = clean;
        boardHud.Visible = !on;
        compactBar.Visible = on && !clean;
        if (on)
        {
            FitStage(SpectatorRect(GetViewport()));
            stage.MoveToFront();
        }
        else
        {
            stage.Position = new(24, 100);
            stage.Size = board.Size = new(1040, 598);
            root.MoveChild(stage, stageIndex);
        }
        if (showingResults) results.MoveToFront();
        board.QueueRedraw();
        RefreshCamera();
    }

    private void RefreshHeader()
    {
        var game = Active;
        string team;
        for (int i = 0; i < 2; i++)
        {
            team = i == 0 ? "A" : "B";
            teamName[i].Text = $"TEAM {team}";
            Tint(teamName[i], TeamColor(game.Content.Palette, team).Lightened(.35f));
            score[i].Text = (i == 0 ? frame.Scores.A : frame.Scores.B).ToString();
        }
        phase.Text = editing ? "試合準備" : game.Status switch
        {
            Progress.Finished => "試合終了",
            Progress.Paused => "一時停止",
            _ => game.IsReplay ? "再生中" : "観戦中"
        };
        Tint(phase, game.Status == Progress.Paused ? Gold : Mint);
        clock.Text = $"{(game.Scenario.Limit - frame.Tick) / 10d:00.0} s";
        boardTitle.Text = game.Scenario.Id switch
        {
            "boundary" => "境界線", "late-bell" => "遅れて届く合図", var id => Short(id, 15)
        };
        boardMode.Text = (game.IsReplay ? "REPLAY" : "FIELD") + "  /  " + Short(game.Scenario.Id.ToUpperInvariant(), 9);
        recordsButton.Disabled = !editing && !game.IsReplay && game.Result == null;
        recordsButton.Text = game.IsReplay ? "再生を終了" : "記録を開く";
        followButton.Disabled = selected == null;
        RefreshCamera();
    }

    private void BuildSetup()
    {
        var p = setupPanel = Card(root, 1080, 100, 336, 776, Surface, Line);
        p.Name = "SetupPanel";
        Text(p, "試合の準備", 23, 19, 282, 42, 23, White, Bold);
        Rect(p, 24, 76, 288, 1, Line);
        Text(p, "プロファイル", 24, 91, 286, 28, 15, Muted, Bold);
        standard = Button(p, "標準", 24, 131, 139, 46, () => Guard(() => ApplyChoice(library.Standard)));
        sample = Button(p, "Late Bell", 173, 131, 139, 46, () => Guard(() => ApplyChoice(library.LateBell)));
        chosenProfile = Text(p, "", 24, 191, 288, 31, 16, Mint, Bold);
        packList = Text(p, "", 24, 225, 288, 49, 14, Muted, Mono);
        Rect(p, 24, 293, 288, 1, Line);
        Text(p, "初期配置", 24, 312, 170, 36, 19, White, Bold);
        Button(p, "初期値に戻す", 191, 312, 121, 36, () =>
        {
            setup.Reset();
            UpdatePreview(false);
            ShowNotice("初期配置に戻しました");
        }, 14);
        for (int i = 0; i < 2; i++)
        {
            int index = i;
            int y = 368 + i * 120;
            setupUnits[i] = Button(p, "", 24, y, 288, 40, () => SelectUnit(PieceAt(index).Id), 16);
            Text(p, "X", 30, y + 49, 39, 42, 18, Muted, Mono);
            Button(p, "−", 76, y + 49, 57, 42, () => Offset(index, -1), 19);
            var field = fields[i] = Input(p, 140, y + 49, 108, 42);
            field.TextSubmitted += _ => field.ReleaseFocus();
            field.FocusExited += () =>
            {
                if (int.TryParse(field.Text, out int x)) Place(PieceAt(index).Id, x);
                else { invalidOnSubmit = true; ShowNotice("X 座標には整数を入力してください", true); RefreshSetup(); }
            };
            Button(p, "+", 255, y + 49, 57, 42, () => Offset(index, 1), 19);
        }
        placementTip = Text(p, "", 24, 602, 288, 33, 14, Mint, Bold);
        Text(p, "俯瞰では地面をクリックして配置。", 24, 639, 294, 28, 15, Muted);
        startButton = Button(p, "試合を開始    →", 24, 693, 288, 60, () =>
        {
            GetViewport().GuiReleaseFocus();
            if (!invalidOnSubmit) Guard(Start);
            invalidOnSubmit = false;
        }, 20, true);

        var footer = setupFooter = Card(root, 24, 714, 1040, 162, Surface, Line);
        Text(footer, "勝利条件", 30, 18, 300, 32, 17, Mint, Bold);
        goal = Text(footer, "", 30, 57, 570, 38, 21, White, Bold);
        arenaEnter = Button(footer, "模擬戦   →", 422, 12, 170, 41, () => Guard(() => EnterFields("arena")), 16, true,
            tooltip: "9種類のユニットに装備を付けて、3秒ごとのカード対戦を観戦します");
        Button(footer, "合同演習   →", 605, 12, 170, 41, () => Guard(() => EnterFields("exercise")), 16,
            tooltip: "海峡で9種類を観戦します。初期配置から装備と予算を変更できます");
        Button(footer, "広域マップ", 605, 60, 170, 41, () => Guard(EnterFields), 16,
            tooltip: "陸と海を生成して観戦する");
        Button(footer, "体験飛行", 605, 108, 170, 41, () => Guard(() =>
        {
            EnterFields();
            fieldDesk!.StartFlight();
        }), 17, tooltip: "島々を巡る24秒間の観戦です。移動・見回しで自由に操作できます。試合は保存しません");
        Text(footer, "開始後は自動進行。個体視点で受け取った情報を確認できます。",
            30, 106, 564, 32, 15, Muted);
        Rect(footer, 800, 23, 1, 116, Line);
        Text(footer, "地上", 832, 26, 58, 30, 15, Muted, Bold);
        Text(footer, "X  0 – 40", 906, 26, 110, 30, 15, White, Mono);
        Text(footer, "空域", 832, 66, 58, 30, 15, Muted, Bold);
        Text(footer, "X  0 – 100", 906, 66, 110, 30, 15, White, Mono);
        Text(footer, "得点", 832, 106, 58, 30, 15, Muted, Bold);
        Text(footer, "1 点先取", 906, 106, 110, 30, 15, Gold, Bold);
    }

    private UnitSpec PieceAt(int i) => setup.Draft.Units.Single(p => p.Team == (i == 0 ? "A" : "B"));

    private void Offset(int index, int amount)
    {
        GetViewport().GuiReleaseFocus();
        var piece = PieceAt(index);
        Place(piece.Id, piece.X + amount);
    }

    private void RefreshSetup()
    {
        Paint(standard, choice.Path == library.Standard.Path);
        Paint(sample, choice.Path == library.LateBell.Path);
        chosenProfile.Text = $"{Short(choice.Title, 13)}   /   検証済み";
        var packs = setup.Content.Lock.Packs;
        packList.Text = string.Join("\n", packs.Take(2).Select(p => $"{Short(p.Id, 19)}  {p.Version}"));
        packList.TooltipText = string.Join("\n", packs.Select(p => $"{p.Id}  {p.Version}"));
        for (int i = 0; i < 2; i++)
        {
            var p = PieceAt(i);
            bool isActive = p.Id == selected;
            Paint(setupUnits[i], isActive);
            setupUnits[i].Text = $"{Short(p.Id, 10)}     /     {(p.Layer == "ground" ? "地上" : "航空")}     Y {p.Y}";
            setupUnits[i].AddThemeColorOverride("font_color", TeamColor(setup.Content.Palette, p.Team).Lightened(.46f));
            if (!fields[i].HasFocus()) fields[i].Text = p.X.ToString();
        }
        placementTip.Text = selected == null ? "配置する駒を選択してください" :
            $"選択中   {Short(selected, 10)}     /     Z {setup.Draft.Marker.Z} 固定";
        goal.Text = $"{setup.Draft.TimeLimitSeconds} 秒以内に中立マーカーに到達すると得点。";
    }
}
