using Godot;
using Parallax.Adapters.Fields;
using Parallax.Adapters.Planning;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.App.Planning;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private LocalSettings local = new("");
    private readonly PlacementCoordinator coordinator = new();
    private Task<FieldContent>? placement;
    private FieldPlanner? chat;
    private PlannerSetup? providerSetup;
    private Button placementSettings = null!, providerSettings = null!;
    private readonly List<Button> controllers = [];
    private Button acceptSettings = null!, manualPlacement = null!;
    private LineEdit modelName = null!, modelPort = null!, modelTimeout = null!;
#if DEBUG
    private IPlacementModel? simulatedModel;
#endif

    private void ProviderOptions()
    {
        var p = Modal("LLM 接続設定", "初期配置と作戦フェーズの回答方法を陣営ごとに設定します。", 1220, 820);
        var current = providerSetup ?? new PlannerSetup(FieldPlanner.LocalRoutes(Draft, local),
            [.. Draft.PhaseTimesSeconds], [.. Draft.Teams.Where(t => t.Phase == "manual").Select(t => t.Id)]);
        PlannerDialog.Mount(p, [.. Draft.Teams.Select(t => (t.Id, t.Name))], Draft.TimeLimitSeconds, current, false,
            config => Guard(() =>
            {
                var candidate = FieldPlanner.Configure(Draft, config.Routes, config.PhaseTimesSeconds, config.ManualPhaseTeams);
                Edit(candidate);
                providerSetup = config;
                CloseDialog();
                Notify("この試合の接続設定を適用しました");
            }), CloseDialog, keyBusy: value => updatingCredentials = value);
    }

    private void PlannerOptions()
    {
        if (providerSetup != null) { ProviderOptions(); return; }
        var p = Modal("初期配置・モデル設定", "この端末の Ollama を使います。作戦の回答方法は「作戦フェーズ」で指定できます。", 764, 632);
        var auto = Draft.Teams.Select(t => t.Placement == "localLlm").ToArray();
        controllers.Clear();
        for (int n = 0; n < Draft.Teams.Length; n++)
        {
            int i = n;
            int x = 32 + (n % 2) * 360, y = 119 + n / 2 * 54;
            Text(p, Short(Draft.Teams[i].Name, 10), x, y, 157, 42, 16, White, Bold);
            void Update()
            {
                controllers[i].Text = auto[i] ? "ローカル LLM" : "手動";
                Paint(controllers[i], auto[i]);
            }
            controllers.Add(Button(p, "", x + 167, y, 169, 42, () => { auto[i] = !auto[i]; Update(); }));
            Update();
        }
        Rect(p, 32, 338, 700, 1, Line);
        Text(p, "モデル名", 32, 356, 346, 29, 15, Muted, Bold);
        Text(p, "ポート", 404, 356, 145, 29, 15, Muted, Bold);
        Text(p, "待ち時間   /   秒", 574, 356, 160, 29, 15, Muted, Bold);
        modelName = Ui.Input(p, 32, 395, 354, 46);
        modelName.MaxLength = 128;
        modelName.PlaceholderText = "例   smollm2:360m";
        modelName.Text = local.Model;
        modelPort = Ui.Input(p, 404, 395, 151, 46);
        modelPort.MaxLength = 5;
        modelPort.Text = local.Port.ToString();
        modelTimeout = Ui.Input(p, 574, 395, 158, 46);
        modelTimeout.Text = local.Seconds.ToString();
        Text(p, "配置時は駒と候補の ID、作戦時は自陣営の時刻・得点・方針と公開課題を送ります。\nローカルモデルを事前に用意してください。手動のみの設定では接続しません。",
            32, 454, 700, 68, 15, Muted);
        Button(p, "キャンセル", 32, 546, 232, 53, CloseDialog);
        acceptSettings = Button(p, "設定を適用", 439, 546, 293, 53, () => Guard(() =>
        {
            if (!int.TryParse(modelPort.Text, out int port)) port = 0;
            if (!int.TryParse(modelTimeout.Text, out int seconds)) seconds = 0;
            var next = new LocalSettings(modelName.Text.Trim(), port, seconds);
            if (auto.Contains(true) || FieldSession.RequiresPhaseModel(Draft))
            {
                try { next.Validate(); }
                catch (ValidationError) { Notify("ローカルモデル名・ポート 1–65535・待ち時間 1–600 秒を確認してください", true); return; }
            }
            var candidate = Draft with
            {
                Teams = [.. Draft.Teams.Select((t, i) => t with { Placement = auto[i] ? "localLlm" : "manual" })]
            };
            if (port > 0 && seconds > 0) local = next;
            Edit(candidate);
            CloseDialog();
            Notify("初期配置の設定を適用しました");
        }), 17, true);
    }

    private void BeginPlacement(bool confirmed = false)
    {
        ReleasePlanner();
        var requests = PlacementRules.Requests(Draft);
        if (requests.IsEmpty && !FieldSession.RequiresPhaseModel(Draft)) { Launch(content); return; }
        if (providerSetup == null)
        {
            try { local.Validate(); }
            catch (ValidationError)
            {
                if (!setup) Prepare(content);
                PlannerOptions();
                return;
            }
        }
        var routes = providerSetup?.Routes ?? FieldPlanner.LocalRoutes(Draft, local);
        int limit = providerSetup?.MaxCalls ?? 30000;
        if (requests.Length > limit)
        {
            Notify($"配置に必要な依頼は {requests.Length} 件です。LLM 接続設定で上限を調整してください", true);
            return;
        }
        var planner = new FieldPlanner(Draft, routes, limit, providerSetup?.MaxOutputTokens ?? 8192);
        if (!confirmed && planner.OpenAiCalls > 0 && limit > 0)
        {
            planner.Dispose(); // No connection or credential lookup before explicit confirmation.
            var card = Modal("OpenAI API の利用確認", "外部へのデータ送信があり、お使いの API キーに利用料金が発生する場合があります。", 810, 369);
            Text(card, $"試合全体で {planner.PlannedCalls} 件を予定   /   うち OpenAI {planner.OpenAiCalls} 件   /   送信上限 {limit} 件",
                32, 115, 746, 44, 17, Mint, Bold);
            Text(card, "配置では駒と候補を番号に置き換えます。作戦時には自陣営の時刻・得点・方針と\n公開課題の種類を送信します。上限に達した場合、以降の方針は維持します。",
                32, 167, 746, 74, 16, White);
            Button(card, "キャンセル", 32, 278, 238, 54, CloseDialog);
            Button(card, "送信を許可して開始", 456, 278, 322, 54, () => { CloseDialog(); Guard(() => BeginPlacement(true)); }, 17, true);
            return;
        }
        chat = planner;
        if (!planner.HasPlacement) { Launch(content); return; }
        var p = Modal("初期配置を依頼中", "全陣営の結果を検証してから配置を確定します。", 650, 269);
        Text(p, $"配置 {requests.Length} 陣営     /     試合全体で {planner.PlannedCalls} 件を予定     /     上限 {limit} 件",
            31, 108, 586, 42, 17, White);
        Button(p, "中止して配置を保つ", 32, 180, 585, 53, CloseDialog);
        IPlacementModel model = planner.Router;
#if DEBUG
        if (simulatedModel != null) model = simulatedModel;
#endif
        placement = coordinator.ProposeAsync(content, model, planner.Timeout);
    }

    private void ReleasePlanner()
    {
        chat?.Dispose();
        chat = null;
    }

    private void StopPlanning()
    {
        if (placement == null) return;
        coordinator.Invalidate();
        placement = null;
        ReleasePlanner();
    }

    private void ReadPlacement()
    {
        if (placement is not { IsCompleted: true } task) return;
        placement = null; // The match continues to spend from this same request budget.
        CloseDialog();
        try
        {
            var accepted = task.GetAwaiter().GetResult();
            Guard(() => Launch(accepted));
        }
        catch (OperationCanceledException) { ReleasePlanner(); Notify("自動配置を中止しました"); }
        catch (ValidationError e)
        {
            int sent = chat?.Router.Calls ?? 0;
            ReleasePlanner();
            string reason = e.Code switch
            {
                "TIMEOUT" => "応答が期限に間に合いませんでした。",
                "HTTP" or "DISCONNECTED" or "OPENAI_HTTP" => "接続先の状態・ネットワーク・モデル名を確認してください。",
                "OPENAI_KEY" or "OPENAI_AUTH" => "LLM 接続設定で OpenAI API キーを確認してください。",
                "OPENAI_RATE" => "OpenAI の利用上限に達しました。",
                "OPENAI_REFUSAL" => "モデルが回答を辞退しました。",
                "CALL_LIMIT" => "試合の送信上限に達しました。",
                "SLOT_DUPLICATE" => "同じ配置先が複数回選ばれました。",
                "SIZE" => "応答または依頼が上限を超えました。",
                _ => "回答が配置条件を満たしていません。"
            };
            var p = Modal("配置を変更できませんでした", reason, 760, 278);
            Text(p, $"{e.Code}     元の配置を保っています。送信済み {sent} 件。", 32, 108, 685, 45, 16);
            Button(p, "中止", 30, 185, 170, 57, CloseDialog);
            manualPlacement = Button(p, "手動で修正", 212, 185, 247, 57, () =>
            {
                var kept = content.Edit(Draft with { Teams = [.. Draft.Teams.Select(t => t with { Placement = "manual" })] });
                var savedSetup = providerSetup;
                CloseDialog();
                Prepare(kept);
                if (savedSetup != null)
                    providerSetup = savedSetup with { Routes = [.. savedSetup.Routes.Where(r => r.Purpose == "phase")] };
                SetupTab(1);
            });
            Button(p, "再試行", 471, 185, 259, 57, () => { CloseDialog(); Guard(Start); }, 17, true);
        }
    }

    public override void _ExitTree()
    {
        StopPlanning();
        StopPhases();
        ReleasePlanner();
        board.EndLook();
        GetWindow().FocusExited -= board.EndLook;
    }
}
