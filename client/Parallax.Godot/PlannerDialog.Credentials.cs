using Godot;
using Parallax.Adapters.Planning;
using Parallax.App;
using static Godot.HorizontalAlignment;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal sealed partial class PlannerDialog
{
    private LineEdit secret = null!;
    private Button temporary = null!, save = null!, clear = null!, delete = null!;
    private bool busy, confirmDelete;

    private void BuildCredentials(Control box)
    {
        Text(box, "OpenAI API キー", 16, 9, 192, 32, 17, Mint, Bold);
        Text(box, "全陣営共通", 217, 9, 135, 32, 14, Muted, Bold, Right);
        Text(box, "接続先    api.openai.com", 16, 44, 336, 28, 15, White);
        Text(box, lockCredentials ? "OpenAI で自動判断中のため変更できません。" : "キーの操作はすぐに反映されます。",
            16, 73, 336, 28, 14, Gold);
        NewInput(box);
        temporary = Button(box, "起動中だけ使う", 16, 159, 161, 39,
            () => ChangeKey(KeyAction.Session), 15);
        save = Button(box, "OS に保存して使う", 190, 159, 162, 39,
            () => ChangeKey(KeyAction.Save), 15);
        clear = Button(box, "一時キーを解除", 16, 207, 161, 39, () => ChangeKey(KeyAction.Clear), 15);
        delete = Button(box, "保存キーを削除", 190, 207, 162, 39, () =>
        {
            if (lockCredentials || busy) return;
            if (confirmDelete) { ChangeKey(KeyAction.Delete); return; }
            confirmDelete = true;
            delete.Text = "削除を確定";
            Report("このゲームの一時キーと OS 保存分が削除されます。\n削除するには「削除を確定」を押してください。環境変数は変更しません。", true);
        }, 15);
        if (lockCredentials)
        {
            secret.PlaceholderText = "自動判断を解除すると変更できます";
            secret.Editable = false;
            temporary.Disabled = clear.Disabled = delete.Disabled = save.Disabled = true;
        }
        Text(box, lockCredentials ? "変更するには「方針」で「自動判断を解除」し、\nもう一度 LLM 接続設定を開いてください。" :
            "優先順    一時キー → 環境変数 → OS 保存分\n環境変数    OPENAI_API_KEY",
            16, 252, 336, 57, 14, lockCredentials ? Gold : Muted);
    }

    // Never echo a key or populate an input from the environment or the OS store.
    private void NewInput(Control parent)
    {
        secret = Entry(parent, "ApiKey", 16, 106, 336, "", 2049);
        secret.Secret = true;
        secret.SecretCharacter = "*";
        secret.VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Password;
        secret.SelectAllOnFocus = false;
        secret.SelectingEnabled = false;
        secret.DragAndDropSelectionEnabled = false;
        secret.MiddleMousePasteEnabled = false;
        secret.ClearButtonEnabled = true;
        secret.PlaceholderText = "変更するときだけ入力";
        secret.AddThemeFontOverride("font", Normal);
        secret.TextChanged += _ => ResetDelete();
    }

    private void ResetDelete()
    {
        if (!confirmDelete) return;
        confirmDelete = false;
        delete.Text = "保存キーを削除";
    }

    private void ForgetInput()
    {
        if (GodotObject.IsInstanceValid(secret)) secret.Text = "";
    }

    private enum KeyAction { Session, Clear, Save, Delete }

    private void SetKeyBusy(bool value)
    {
        busy = accept.Disabled = dismiss.Disabled = value;
        temporary.Disabled = clear.Disabled = delete.Disabled = save.Disabled = lockCredentials || value;
        secret.Editable = !lockCredentials && !value;
        keyBusy?.Invoke(value);
    }

    private async void ChangeKey(KeyAction action)
    {
        if (busy || lockCredentials) return;
        ResetDelete();
        bool entering = action is KeyAction.Session or KeyAction.Save;
        string key = entering ? secret.Text : "";
        if (entering && (key.Length is < 1 or > 2048 || key.Any(c => c < '!' || c > '~')))
        {
            Report("新しい API キーを入力してください。空白文字は使用できません。", true);
            return;
        }
        if (!entering && secret.Text.Length > 0)
        {
            Report("キー欄の入力を消してから解除・削除してください。", true);
            return;
        }
        SetKeyBusy(true);
        Report("キー設定を更新しています。");
        bool ok;
        try
        {
            // Unlocking an OS store may require a user prompt. Never block the Godot thread.
            ok = await Task.Run(() =>
            {
                if (action == KeyAction.Delete) return ApiKeyVault.Delete();
                if (action == KeyAction.Save) return ApiKeyVault.Save(key);
                ApiKeyVault.SetSession(action == KeyAction.Session ? key : null);
                return true;
            });
        }
        catch (Exception e) when (e is ValidationError or InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            ok = false;
        }
        finally { key = ""; }

        if (!GodotObject.IsInstanceValid(panel) || !panel.IsInsideTree()) return;
        SetKeyBusy(false);
        if (ok && entering)
        {
            // Dispose of the field itself, including its edit history.
            var parent = (Control)secret.GetParent();
            ForgetInput();
            parent.RemoveChild(secret);
            secret.QueueFree();
            NewInput(parent);
        }
        Report((ok, action) switch
        {
            (true, KeyAction.Session) => "この起動中だけキーを使用します。OS 保存分は変更していません。",
            (true, KeyAction.Save) => "キーを OS に保存しました。今回から使用します。",
            (true, KeyAction.Clear) => "一時キーを解除しました。環境変数または OS 保存分を使用します。",
            (true, KeyAction.Delete) => "一時キーと OS 保存分を削除しました。環境変数は変更していません。",
            (false, KeyAction.Save) => "OS に保存できませんでした。起動中だけ使うこともできます。",
            (false, KeyAction.Delete) => "OS 保存分を削除できませんでした。一時キーは解除済みです。\n次回は環境変数、OS 保存分の順で使用します。",
            _ => "キー設定を更新できませんでした。"
        }, !ok);
    }
}
