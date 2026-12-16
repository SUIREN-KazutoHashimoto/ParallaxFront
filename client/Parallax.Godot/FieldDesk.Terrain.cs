using System.Collections.Immutable;
using Godot;
using Parallax.App;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private string brush = "select";
    private int brushValue = 2, brushRadius;
    private readonly Dictionary<string, Button> brushes = [];
    private Button waterLevel = null!, regions = null!, updateRules = null!;
    private LineEdit timing = null!;
    private static readonly string[] Climates = ["clear", "haze", "rain"];

    private void TerrainTools()
    {
        editorTip.Text = "地図をなぞって編集します。X・Z の指定もできます。\nブラシの値は高さ・深度または増減量です。";
        brushes.Clear();
        string[] codes = ["select", "height", "raise", "lower", "land", "water", "groundOn", "groundOff", "airOn", "airOff"];
        string[] labels = ["選択のみ", "標高指定", "盛り上げる", "削る", "陸地", "水域・海底", "地上を許可", "地上を禁止", "空域を許可", "空域を禁止"];
        for (int j = 0; j < codes.Length; j++)
        {
            int i = j;
            brushes[codes[i]] = Button(body, labels[i], i % 2 * 165, i / 2 * 43, 155, 37, () => Tool(codes[i]), 15);
        }
        Field(body, "ブラシの値", "height", brushValue, 226, 0, 153);
        Field(body, "半径   /   セル", "radius", brushRadius, 226, 166, 154);
        Field(body, "海面の標高", "sea", Editing.Map.SeaLevel, 314, 0, 153);
        waterLevel = Button(body, "海面を変更", 166, 345, 154, 39, () => Change(() =>
            work!.WaterLevel(Value("sea", -48, 48))), 15);
        regions = Button(body, "空域の上限・海上と水中の設定", 0, 412, 320, 44, RegionOptions, 15);
        Text(body, "領域の緑は許可、赤は禁止を表します。", 0, 469, 320, 32, 14, Muted);
        Tool(brush);
    }

    private void Tool(string value)
    {
        brush = value;
        foreach (var (id, b) in brushes) Paint(b, id == value);
        board.Mask = brush switch { "groundOn" or "groundOff" => "ground", "airOn" or "airOff" => "air", _ => "" };
        settings["height"].Editable = brush != "select" && board.Mask == "";
        settings["radius"].Editable = brush != "select";
        board.QueueRedraw();
    }

    private void RegionOptions()
    {
        var p = Modal("行動範囲", "空域の上限は海面より上に指定してください。", 648, 395);
        var r = Editing.Regions;
        bool surface = r.Surface, under = r.Underwater;
        Text(p, "空域の上限", 32, 120, 188, 42, 16, White, Bold);
        var ceiling = Ui.Input(p, 265, 120, 350, 42);
        ceiling.Text = r.AirCeiling.ToString();
        var boat = Button(p, "", 32, 192, 280, 48, () => { });
        var sub = Button(p, "", 334, 192, 280, 48, () => { });
        void Update()
        {
            boat.Text = surface ? "海上    許可" : "海上    禁止";
            sub.Text = under ? "水中    許可" : "水中    禁止";
            Paint(boat, surface);
            Paint(sub, under);
        }
        boat.Pressed += () => { surface = !surface; Update(); };
        sub.Pressed += () => { under = !under; Update(); };
        Update();
        Button(p, "領域を適用", 32, 309, 582, 52, () => Change(() =>
        {
            if (!int.TryParse(ceiling.Text, out int v) || v is < 1 or > 128 || v <= Editing.Map.SeaLevel)
                throw new ValidationError("INPUT", "上限は海面より高い 1–128 の整数で入力してください");
            work!.Apply("領域", Editing with { Regions = r with { AirCeiling = v, Surface = surface, Underwater = under } });
            CloseDialog();
        }), 17, true);
    }

    private void RuleTools()
    {
        editorTip.Text = "時刻と天候は見た目にだけ影響します。\n試合の長さと作戦時刻は秒単位で入力してください。";
        var rule = Editing.ScoreRule;
        Field(body, "制限時間   /   秒", "duration", Editing.TimeLimitSeconds, 0, 0, 153);
        Field(body, "目標得点", "limit", rule.Limit, 0, 166, 154);
        Field(body, "通常得点", "regular", rule.CollectPoints, 81, 0, 153);
        Field(body, "ボーナス得点", "bonus", rule.BonusPoints, 81, 166, 154);
        Field(body, "時刻   /   0 – 23", "hour", Editing.Environment.Hour, 162, 0, 153);
        Text(body, "天候", 166, 162, 154, 25, 14, Muted, Bold);
        var weather = Option(body, 166, 193, 154, 39, ["晴れ", "かすみ", "雨"], Array.IndexOf(Climates, Editing.Environment.Weather));
        Text(body, "同着時", 0, 250, 90, 41, 15, Muted, Bold);
        var tie = Option(body, 97, 250, 223, 41, ["各陣営に加点", "陣営 ID 順で 1 陣営"], rule.Simultaneous == "first" ? 1 : 0);
        Text(body, "作戦時刻   /   空欄で無効", 0, 310, 320, 29, 14, Muted, Bold);
        timing = Ui.Input(body, 0, 346, 320, 43);
        timing.MaxLength = 18000;
        timing.PlaceholderText = "例   5, 10, 15";
        timing.Text = string.Join(", ", Editing.PhaseTimesSeconds);
        updateRules = Button(body, "条件と環境を適用", 0, 422, 320, 51, () => Change(() =>
        {
            var times = new List<int>();
            if (!string.IsNullOrWhiteSpace(timing.Text))
            {
                foreach (string text in timing.Text.Split([',', '，', '、']))
                {
                    if (!int.TryParse(text.Trim(), out int sec)) throw new ValidationError("INPUT", "作戦時刻は秒数をカンマで区切ってください");
                    times.Add(sec);
                }
            }
            work!.Apply("条件", Editing with
            {
                ScoreRule = new(Value("regular", 1, 1000), Value("bonus", 1, 1000), Value("limit", 1, 100000),
                    tie.Selected == 0 ? "share" : "first"),
                TimeLimitSeconds = Value("duration", 1, 3600),
                Environment = new Lighting(Value("hour", 0, 23), Climates[weather.Selected]),
                PhaseTimesSeconds = [.. times]
            });
        }), 16);
    }

    private static OptionButton Option(Node parent, int x, int y, int w, int h, IEnumerable<string> labels, int selected)
    {
        var b = new OptionButton
        {
            ClipText = true, FitToLongestItem = false, FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand
        };
        b.AddThemeFontOverride("font", Bold);
        b.AddThemeFontSizeOverride("font_size", 15);
        b.GetPopup().AddThemeFontOverride("font", Normal);
        b.GetPopup().AddThemeFontSizeOverride("font_size", 16);
        b.GetPopup().MaxSize = new(550, 480);
        b.GetPopup().AddThemeStyleboxOverride("panel", Style(Surface, Line));
        b.GetPopup().AddThemeConstantOverride("v_separation", 9);
        foreach (string label in labels) b.AddItem(label);
        b.Select(Math.Clamp(selected, -1, b.ItemCount - 1));
        Paint(b);
        return Add(parent, b, x, y, w, h);
    }

    private static LineEdit Plain(Node parent, int x, int y, int w, int h, string text, int length = 48)
    {
        var f = Ui.Input(parent, x, y, w, h);
        f.MaxLength = length;
        f.AddThemeFontOverride("font", Normal);
        f.AddThemeFontSizeOverride("font_size", 17);
        f.Text = text;
        return f;
    }
}
