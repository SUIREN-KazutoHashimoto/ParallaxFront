using Godot;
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
    private OllamaChat? chat;
    private Button placementSettings = null!;
    private readonly List<Button> controllers = [];
    private Button acceptSettings = null!, manualPlacement = null!;
    private LineEdit modelName = null!, modelPort = null!, modelTimeout = null!;
#if DEBUG
    private IPlacementModel? simulatedModel;
#endif

    private void PlannerOptions()
    {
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

    private void BeginPlacement()
    {
        bool place = !PlacementRules.Requests(Draft).IsEmpty;
        if (place || FieldSession.RequiresPhaseModel(Draft))
        {
            try { local.Validate(); }
            catch (ValidationError)
            {
                if (!setup) Prepare(content);
                PlannerOptions();
                return;
            }
        }
        if (!place) { Launch(content); return; }
        var p = Modal("初期配置を依頼中", "全陣営の結果を検証してから配置を確定します。", 650, 269);
        Text(p, $"127.0.0.1    /    {Short(local.Model, 23)}     最大 {local.Seconds} 秒 / 陣営", 31, 108, 586, 42, 17, White);
        Button(p, "中止して配置を保つ", 32, 180, 585, 53, CloseDialog);
        chat = new OllamaChat(local);
        IPlacementModel model = chat;
#if DEBUG
        if (simulatedModel != null) model = simulatedModel;
#endif
        placement = coordinator.ProposeAsync(content, model, local.Timeout);
    }

    private void StopPlanning()
    {
        if (placement == null) return;
        coordinator.Invalidate();
        placement = null;
        chat?.Dispose();
        chat = null;
    }

    private void ReadPlacement()
    {
        if (placement is not { IsCompleted: true } task) return;
        CloseDialog();
        try
        {
            var accepted = task.GetAwaiter().GetResult();
            Guard(() => Launch(accepted, placed: true));
        }
        catch (OperationCanceledException) { Notify("自動配置を中止しました"); }
        catch (ValidationError e)
        {
            string reason = e.Code switch
            {
                "TIMEOUT" => "応答が期限に間に合いませんでした。",
                "HTTP" or "DISCONNECTED" => "モデル名と Ollama の起動状態・ポートを確認してください。",
                "SLOT_DUPLICATE" => "同じ配置先が複数回選ばれました。",
                "SIZE" => "応答または依頼が上限を超えました。",
                _ => "回答が配置条件を満たしていません。"
            };
            var p = Modal("配置を変更できませんでした", reason, 760, 278);
            Text(p, $"{e.Code}     手動で編集した配置を保っています。", 32, 108, 685, 45, 16);
            Button(p, "中止", 30, 185, 170, 57, CloseDialog);
            manualPlacement = Button(p, "手動で修正", 212, 185, 247, 57, () =>
            {
                var kept = content.Edit(Draft with { Teams = [.. Draft.Teams.Select(t => t with { Placement = "manual" })] });
                CloseDialog();
                Prepare(kept);
                SetupTab(1);
            });
            Button(p, "再試行", 471, 185, 259, 57, () => { CloseDialog(); Guard(Start); }, 17, true);
        }
    }

    public override void _ExitTree()
    {
        StopPlanning();
        StopPhases();
        board.EndLook();
        GetWindow().FocusExited -= board.EndLook;
    }
}
