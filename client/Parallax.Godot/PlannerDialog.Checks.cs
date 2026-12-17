#if DEBUG
using Godot;
using Parallax.Adapters.Planning;

namespace Parallax.Client;

internal sealed partial class PlannerDialog
{
    // Only inspect the settings payload. No model, OS store, environment, or real key is used.
    internal static int Checks(Control host)
    {
        int passed = 0;
        void Check(bool condition, string feature)
        {
            if (!condition) throw new InvalidOperationException("LLM dialog check failed: " + feature);
            passed++;
        }
        static void Press(Button button) => button.EmitSignal(BaseButton.SignalName.Pressed);
        static void Type(LineEdit field, string text)
        {
            field.Text = text;
            field.EmitSignal(LineEdit.SignalName.TextChanged, text);
        }
        var test = Ui.Add(host, new Panel { Visible = false }, 0, 0, 1220, 820);
        PlannerSetup? output = null;
        bool updating = false, cancelled = false;
        var dialog = new PlannerDialog(test, [("A", "攻撃"), ("B", "防衛")], 900,
            new([], [], []), true, result => output = result, () => cancelled = true, keyBusy: value => updating = value);
        Check(dialog.secret.Secret && dialog.secret.Text.Length == 0, "credential masking");
        dialog.SetKeyBusy(true);
        Press(dialog.dismiss);
        Press(dialog.accept);
        Check(updating && !dialog.secret.Editable && dialog.dismiss.Disabled && dialog.accept.Disabled &&
            !cancelled && output == null, "key update blocks dismiss and apply");
        dialog.SetKeyBusy(false);
        Check(!updating && dialog.secret.Editable && !dialog.dismiss.Disabled && !dialog.accept.Disabled, "key update releases modal");
        Press(dialog.accept);
        Check(output is { Routes.Length: 0, ManualPhaseTeams.Length: 0 }, "offline default");
        output = null;
        Press(test.GetNode<Button>("Placement/openai"));
        Press(test.GetNode<Button>("Phase/ollama"));
        var placed = test.GetNode<LineEdit>("Placement/Model");
        var phase = test.GetNode<LineEdit>("Phase/Model");
        Type(placed, "gpt-4.1-mini");
        Type(phase, "unit-test:1");
        Type(dialog.schedule, "30, 60, 900");
        Press(dialog.tabs[1]);
        Check(!placed.Editable && !phase.Editable, "independent controls");
        Press(test.GetNode<Button>("Phase/openai"));
        Type(phase, "test-model");
        Press(dialog.tabs[0]);
        Check(placed.Text == "gpt-4.1-mini" && phase.Text == "unit-test:1", "switch preserves models");
        Check(dialog.estimate.Text.Contains("OpenAI  3") && dialog.estimate.Text.Contains("Ollama  2"),
            "call counts skip final tick");
        Type(dialog.schedule, "30, 30");
        Press(dialog.accept);
        Check(output == null, "reject duplicated phase");
        Type(dialog.schedule, "20、40");
        Type(dialog.outputLimit, "15");
        Press(dialog.accept);
        Check(output == null, "reject token limit");
        Type(dialog.outputLimit, "321");
        Type(dialog.callLimit, "4");
        Press(dialog.accept);
        Check(output is { Routes.Length: 3, MaxCalls: 4, MaxOutputTokens: 321 } &&
            output.PhaseTimesSeconds.SequenceEqual([20, 40]) &&
            output.Routes[1] == new PlannerRoute("A", "phase", "ollama", "unit-test:1") &&
            output.Routes[2] == new PlannerRoute("B", "phase", "openai", "test-model"), "mixed teams");
        test.QueueFree();

        var locked = Ui.Add(host, new Panel { Visible = false }, 0, 0, 1220, 820);
        output = null;
        var live = new PlannerDialog(locked, [("A", "攻撃"), ("B", "防衛")], 900,
            new([new("A", "phase", "openai", "desk-test")], [20], []), true, result => output = result,
            () => { }, lockCredentials: true);
        Check(!live.secret.Editable && live.temporary.Disabled && live.save.Disabled && live.clear.Disabled &&
            live.delete.Disabled && !live.accept.Disabled && !live.dismiss.Disabled, "lock only credentials");
        Press(locked.GetNode<Button>("Phase/keep"));
        Press(live.accept);
        Check(output is { Routes.Length: 0 }, "live match still permits a new setup");
        locked.QueueFree();

        var field = Ui.Add(host, new Panel { Visible = false }, 0, 0, 1220, 820);
        output = null;
        var teams = Enumerable.Range(1, 8).Select(n => ($"T{n}", $"Team {n}")).ToArray();
        var wide = new PlannerDialog(field, teams, 100, new([], [15], ["T1"]), false,
            result => output = result, () => { });
        Press(wide.tabs[^1]);
        Press(field.GetNode<Button>("Phase/manual"));
        Press(wide.accept);
        Check(output != null && output.ManualPhaseTeams.SequenceEqual(["T1", "T8"]), "wide manual teams");
        field.QueueFree();
        return passed;
    }
}
#endif
