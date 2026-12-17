using System.Globalization;
using Godot;
using Parallax.Adapters.Planning;
using Parallax.App;
using static Godot.HorizontalAlignment;
using static Parallax.Client.Ui;

namespace Parallax.Client;

// A live session preference, never part of a scenario or MOD. No credentials are held here.
internal sealed record PlannerSetup(PlannerRoute[] Routes, int[] PhaseTimesSeconds, string[] ManualPhaseTeams,
    int MaxCalls = 12, int MaxOutputTokens = 8192);

/// <summary>The two desks provide their own 1220×820 modal, title and close controls.</summary>
internal sealed partial class PlannerDialog
{
    private readonly Control panel;
    private readonly (string Id, string Name)[] teams;
    private readonly int seconds;
    private readonly bool operation;
    private readonly Action<PlannerSetup> apply;
    private readonly Button[] tabs;
    private readonly Label[] summaries;
    private readonly Choice[,] choices;
    private readonly Lane[] lanes;
    private readonly LineEdit schedule, callLimit, outputLimit;
    private readonly Label estimate, disclosure, message;
    private readonly Button accept, dismiss;
    private readonly bool lockCredentials;
    private readonly Action<bool>? keyBusy;
    private int selected;

    internal static void Mount(Control panel, (string Id, string Name)[] teams, int seconds, PlannerSetup current,
        bool operation, Action<PlannerSetup> apply, Action cancel, bool lockCredentials = false,
        Action<bool>? keyBusy = null)
    {
        if (teams.Length == 0)
        {
            Text(panel, "陣営を追加してから設定してください。", 30, 115, 1100, 40, 17, Gold, Bold);
            return;
        }
        _ = new PlannerDialog(panel, teams, seconds, current, operation, apply, cancel, lockCredentials, keyBusy);
    }

    private PlannerDialog(Control panel, (string Id, string Name)[] teams, int seconds, PlannerSetup current,
        bool operation, Action<PlannerSetup> apply, Action cancel, bool lockCredentials = false,
        Action<bool>? keyBusy = null)
    {
        this.panel = panel;
        this.teams = teams;
        this.seconds = seconds;
        this.operation = operation;
        this.lockCredentials = lockCredentials;
        this.keyBusy = keyBusy;
        this.apply = apply;
        if (operation)
            Text(panel, "設定を適用すると現在の編成から新しい試合を準備します。準備が終わったら再生してください。",
                26, 74, 1160, 28, 15, Muted);

        var sidebar = Card(panel, 24, 106, 216, 520, Tile, Line);
        Text(sidebar, "陣営", 16, 10, 64, 32, 16, Mint, Bold);
        Text(sidebar, "配置   /   方針", 80, 10, 120, 32, 14, Muted, Bold, Right);
        tabs = new Button[teams.Length];
        summaries = new Label[teams.Length];
        choices = new Choice[teams.Length, 2];
        for (int i = 0; i < teams.Length; ++i)
        {
            string id = teams[i].Id;
            for (int k = 0; k < 2; ++k)
            {
                var route = current.Routes.FirstOrDefault(r => r.TeamId == id && r.Purpose == Purpose(k));
                choices[i, k] = new Choice(route, k == 0 || (!operation && current.ManualPhaseTeams.Contains(id))
                    ? "manual" : "keep");
            }
            int row = i;
            string title = id == teams[i].Name ? id : $"{Short(id, 5)}   {Short(teams[i].Name, 10)}";
            var tab = tabs[i] = Button(sidebar, "", 8, 50 + i * 58, 200, 54, () => Choose(row),
                tooltip: $"{id}   {teams[i].Name}");
            Text(tab, title, 10, 1, 180, 27, 15, White, Bold);
            summaries[i] = Text(tab, "", 10, 26, 180, 24, 14, Muted);
        }
        if (teams.Length <= 6)
        {
            Rect(sidebar, 16, 427, 184, 1, Line);
            Text(sidebar, "陣営ごとに切替可能です。\n配置と方針には別のモデルを\n指定できます。",
                14, 433, 188, 76, 14, Muted);
        }

        lanes = [new Lane(this, 0, 106), new Lane(this, 1, 290)];
        var timing = Card(panel, 252, 474, 564, 152, Tile, Line);
        Text(timing, "作戦フェーズの時刻", 16, 9, 238, 33, 17, Mint, Bold);
        Text(timing, $"全陣営共通   /   開始から 1～{seconds} 秒", 248, 9, 300, 33, 14, Muted, Bold, Right);
        schedule = Entry(timing, "PhaseTimes", 16, 50, 428, string.Join(", ", current.PhaseTimesSeconds), 22000);
        schedule.PlaceholderText = seconds > 90 ? "30, 60, 90" : "3, 5";
        Button(timing, "クリア", 454, 50, 94, 40, () => { schedule.Text = ""; UpdateSummary(); }, 15);
        Text(timing, "秒数を小さい順にカンマで区切ります。指定時刻に一時停止し、\n両陣営の回答をまとめて反映します。空欄のときは開催しません。",
            16, 96, 532, 50, 15, Muted);

        var settings = Card(panel, 828, 106, 368, 520, Tile, Line);
        BuildCredentials(settings);
        Rect(settings, 16, 318, 336, 1, Line);
        Text(settings, "利用上限", 16, 331, 146, 28, 17, Mint, Bold);
        Text(settings, "全陣営共通", 185, 331, 166, 28, 14, Muted, Bold, Right);
        Text(settings, "試合ごとの総回数", 16, 370, 165, 28, 14, White, Bold);
        Text(settings, "出力トークン数 / 回", 190, 370, 165, 28, 14, White, Bold);
        callLimit = Entry(settings, "MaxCalls", 16, 405, 161, current.MaxCalls.ToString(), 6);
        outputLimit = Entry(settings, "MaxTokens", 190, 405, 162, current.MaxOutputTokens.ToString(), 6);
        Text(settings, "回数は両サービスの合計です。出力上限は\nOpenAI の各回答に適用します。",
            16, 453, 336, 56, 15, Muted);

        var totals = Card(panel, 24, 638, 1172, 82, Ink, Line);
        estimate = Text(totals, "", 16, 4, 1140, 35, 17, White, Bold);
        disclosure = Text(totals, "", 16, 39, 1140, 34, 15, Muted);
        message = Text(panel, "", 28, 733, 733, 62, 15, Muted, Bold);
        dismiss = Button(panel, "キャンセル", 770, 742, 144, 52, () => { if (!busy) cancel(); });
        accept = Button(panel, "", 926, 742, 270, 52, Submit, 16, true);
        accept.Name = "ApplyPlanner";
        schedule.TextChanged += _ => UpdateSummary();
        callLimit.TextChanged += _ => UpdateSummary();
        panel.TreeExiting += ForgetInput;
        Choose(0);
    }

    private static string Purpose(int column) => column == 0 ? "placement" : "phase";
    private static string Caption(string provider) => provider switch
    {
        "ollama" => "Ollama", "openai" => "OpenAI", "keep" => "維持", _ => "手動"
    };

    private static LineEdit Entry(Control parent, string name, int x, int y, int w, string value, int length)
    {
        var field = Ui.Input(parent, x, y, w, 40);
        field.Name = name;
        field.AddThemeFontSizeOverride("font_size", 16);
        field.MaxLength = length;
        field.Text = value;
        if (w > 200) field.Alignment = Left;
        return field;
    }

    private void Choose(int row)
    {
        selected = row;
        foreach (var lane in lanes) lane.Load();
        UpdateSummary();
    }

    // Preserve typed values when a user compares providers or switches between teams.
    private sealed class Choice(PlannerRoute? route, string fallback)
    {
        internal string Provider = route?.Provider ?? fallback;
        internal string LocalModel = route?.Provider == "ollama" ? route.Model : "";
        internal string CloudModel = route?.Provider == "openai" ? route.Model : "gpt-4.1-mini";
        internal string Port = (route?.Port ?? 11434).ToString();
        internal string Timeout = (route?.Seconds ?? 60).ToString();
    }

    private sealed class Lane
    {
        private readonly PlannerDialog owner;
        private readonly int column;
        private readonly Button[] buttons;
        private readonly string[] providers;
        private readonly LineEdit model, port, timeout;
        private Choice Draft => owner.choices[owner.selected, column];

        internal Lane(PlannerDialog owner, int column, int y)
        {
            this.owner = owner;
            this.column = column;
            var box = Card(owner.panel, 252, y, 564, 172, Tile, Line);
            box.Name = column == 0 ? "Placement" : "Phase";
            Text(box, column == 0 ? "初期配置" : "作戦方針", 16, 7, 208, 31, 17, Mint, Bold);
            Text(box, column == 0 ? "試合開始前" : "指定時刻ごと", 313, 7, 235, 31, 14, Muted, Bold, Right);
            providers = column == 0 ? ["manual", "ollama", "openai"] : owner.operation
                ? ["keep", "ollama", "openai"] : ["keep", "manual", "ollama", "openai"];
            int stride = 540 / providers.Length;
            buttons = new Button[providers.Length];
            for (int i = 0; i < providers.Length; ++i)
            {
                string name = providers[i];
                buttons[i] = Button(box, Caption(name), 16 + stride * i, 44, stride - 8, 36, () =>
                {
                    Draft.Provider = name;
                    Load();
                    owner.UpdateSummary();
                }, 15);
                buttons[i].Name = name;
            }
            Text(box, "モデル", 16, 85, 247, 28, 14, Muted, Bold);
            Text(box, "ポート", 329, 85, 95, 28, 14, Muted, Bold);
            Text(box, "待ち時間 / 秒", 434, 85, 114, 28, 14, Muted, Bold);
            model = Entry(box, "Model", 16, 115, 303, "", 129);
            port = Entry(box, "Port", 329, 115, 95, "", 6);
            timeout = Entry(box, "Timeout", 434, 115, 114, "", 4);
            model.TextChanged += text =>
            {
                if (Draft.Provider == "openai") Draft.CloudModel = text;
                if (Draft.Provider == "ollama") Draft.LocalModel = text;
            };
            port.TextChanged += text => Draft.Port = text;
            timeout.TextChanged += text => Draft.Timeout = text;
        }

        internal void Load()
        {
            for (int i = 0; i < buttons.Length; ++i) Paint(buttons[i], primary: providers[i] == Draft.Provider);
            bool local = Draft.Provider == "ollama";
            model.Editable = timeout.Editable = local || Draft.Provider == "openai";
            port.Editable = local;
            model.PlaceholderText = local ? "smollm2:360m" : "";
            model.Text = local ? Draft.LocalModel : model.Editable ? Draft.CloudModel : "";
            port.Text = local ? Draft.Port : "";
            timeout.Text = timeout.Editable ? Draft.Timeout : "";
        }
    }

    private static int Number(string value) =>
        int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int result) ? result : -1;

    private int[]? Times()
    {
        if (string.IsNullOrWhiteSpace(schedule.Text)) return [];
        int[] times = schedule.Text.Split([',', '，', '、']).Select(Number).ToArray();
        int previous = 0;
        foreach (int sec in times)
        {
            if (sec <= previous || sec > seconds) return null;
            previous = sec;
        }
        return times;
    }

    private void UpdateSummary()
    {
        int[]? times = Times();
        bool scheduled = !operation || Enumerable.Range(0, teams.Length).Any(i => choices[i, 1].Provider != "keep");
        int phases = scheduled && times != null ? times.Count(t => t < seconds) : 0;
        int paid = 0, local = 0;
        bool cloud = false;
        for (int i = 0; i < teams.Length; ++i)
        {
            Paint(tabs[i], i == selected);
            summaries[i].Text = $"{Caption(choices[i, 0].Provider)}   /   {Caption(choices[i, 1].Provider)}";
            Tint(summaries[i], i == selected ? Mint : Muted);
            for (int k = 0; k < 2; ++k)
            {
                int count = k == 0 ? 1 : phases;
                if (choices[i, k].Provider == "openai") { cloud = true; paid += count; }
                if (choices[i, k].Provider == "ollama") local += count;
            }
        }
        int limit = Number(callLimit.Text);
        bool exceeded = limit >= 0 && paid + local > limit;
        estimate.Text = times == null ? "予定回数を計算できません。作戦時刻を確認してください。" :
            $"問い合わせ予定    OpenAI  {paid} 回    /    Ollama  {local} 回      ・      作戦フェーズ  {phases} 回" +
            (exceeded ? "      ・      総回数の上限以降は問い合わせません" : "");
        Tint(estimate, times == null || exceeded ? Gold : White);
        disclosure.Text = cloud
            ? "OpenAI には選択した用途に応じて配置候補や自陣営に公開済みの情報を送ります。API 利用料はキーの所有者が負担します。"
            : "OpenAI への送信はありません。Ollama を使う場合はこの端末でモデルを起動してください。";
        Tint(disclosure, cloud ? Gold : Muted);
        accept.Text = (operation, cloud) switch
        {
            (true, true) => "OpenAI 利用で新規試合を準備", (true, false) => "新規試合を準備",
            (false, true) => "OpenAI 利用を設定", _ => "設定を適用"
        };
    }

    private void Report(string text, bool error = false)
    {
        message.Text = text;
        Tint(message, error ? Red : Mint);
    }

    private void Submit()
    {
        if (busy) return;
        if (!string.IsNullOrEmpty(secret.Text))
        {
            Report("入力したキーの使い方を選ぶか、キー欄を空にしてください。", true);
            return;
        }
        int calls = Number(callLimit.Text), tokens = Number(outputLimit.Text);
        if (calls is < 0 or > 30000 || tokens is < 16 or > 32768)
        {
            Report("総回数は 0～30000、出力トークン数は 16～32768 で入力してください。", true);
            return;
        }
        if (Times() is not { } times)
        {
            Report($"作戦時刻は 1～{seconds} 秒の整数を重複なしで小さい順に入力してください。", true);
            return;
        }
        List<PlannerRoute> routes = [];
        List<string> manual = [];
        for (int i = 0; i < teams.Length; ++i)
        {
            string team = teams[i].Id;
            if (choices[i, 1].Provider == "manual") manual.Add(team);
            for (int k = 0; k < 2; ++k)
            {
                var draft = choices[i, k];
                if (draft.Provider is not ("openai" or "ollama")) continue;
                bool local = draft.Provider == "ollama";
                var route = new PlannerRoute(team, Purpose(k), draft.Provider,
                    (local ? draft.LocalModel : draft.CloudModel).Trim(), local ? Number(draft.Port) : 11434,
                    Number(draft.Timeout));
                try { route.Validate(); }
                catch (ValidationError)
                {
                    Choose(i);
                    string section = k == 0 ? "初期配置" : "作戦方針";
                    Report($"{Short(team)} の{section}    /    モデル名" + (local ? "、ポート 1～65535" : "") +
                        "、待ち時間 1～600 秒を確認してください。", true);
                    return;
                }
                routes.Add(route);
            }
        }
        apply(new([.. routes], times, [.. manual], calls, tokens));
    }
}
