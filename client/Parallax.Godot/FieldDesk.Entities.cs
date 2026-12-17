using Godot;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core.Fields;
using static Parallax.Client.Ui;

namespace Parallax.Client;

internal partial class FieldDesk
{
    private int indexEntity;
    private UnitType[] editCatalog = [];
    private UnitType[]? additionalTypes;
    private bool slotMode;
    private OptionButton entity = null!, teamSelect = null!, kindSelect = null!, levelSelect = null!,
        assignment = null!, phasePlan = null!;
    private Button addEntity = null!, putEntity = null!, removeEntity = null!, duplicate = null!, keep = null!, toggleSlot = null!;
    private LineEdit entityId = null!, teamDisplay = null!, accent = null!;
    private Label destination = null!;
    private string currentKind = "";
    private string[] currentIds = [];
    private bool pinned;
    private static readonly string[] Layers = ["ground", "air", "surface", "underwater"];
    private static readonly string[] Plans = ["keep", "manual", "localLlm"];

    private FieldUnit? CurrentUnit() => !slotMode && indexEntity >= 0 && indexEntity < Editing.Roster.Length
        ? Editing.Roster[indexEntity] : null;

    private void CycleEntity(int delta)
    {
        if (editTab is 0 or 4 || currentIds.Length == 0) return;
        int n = indexEntity == -1 && delta < 0 ? currentIds.Length - 1
            : (indexEntity + currentIds.Length + delta) % currentIds.Length;
        ChooseEntity(n);
    }

    private void ChooseEntity(int index)
    {
        indexEntity = index;
        SyncEntityCell();
        EditorTab(editTab);
        RedrawEditor();
    }

    private void SyncEntityCell()
    {
        if (indexEntity < 0) return;
        var point = currentKind switch
        {
            "unit" => Editing.Roster[indexEntity].Position,
            "slot" => Editing.Slots[indexEntity].Position,
            "task" => new Cell(Editing.Tasks[indexEntity].X, 0, Editing.Tasks[indexEntity].Z),
            _ => new Cell(editX, 0, editZ)
        };
        editX = Math.Clamp(point.X, 0, Editing.Map.Width - 1);
        editZ = Math.Clamp(point.Z, 0, Editing.Map.Depth - 1);
    }

    // History can move, delete or reorder items. Preserve the selection by ID and discard a stale destination.
    private void RestoreEdit(bool forward)
    {
        Change(() =>
        {
            string? id = editTab is 1 or 2 or 3 && indexEntity >= 0 ? currentIds[indexEntity] : null;
            if (forward) work!.Redo();
            else work!.Undo();
            if (id == null) return;
            indexEntity = currentKind switch
            {
                "unit" => Array.FindIndex(Editing.Roster.ToArray(), u => u.Id == id),
                "slot" => Array.FindIndex(Editing.Slots.ToArray(), s => s.Id == id),
                "task" => Array.FindIndex(Editing.Tasks.ToArray(), t => t.Id == id),
                "team" => Array.FindIndex(Editing.Teams.ToArray(), t => t.Id == id),
                _ => -1
            };
            SyncEntityCell();
        });
    }

    private static string NewId(string prefix, IEnumerable<string> existing)
    {
        var ids = existing.ToHashSet(StringComparer.Ordinal);
        for (int i = 1; ; i++)
            if (!ids.Contains(prefix + i)) return prefix + i;
    }

    private string? PickEntity(string kind, IEnumerable<string> ids)
    {
        if (currentKind != kind) indexEntity = -1;
        currentKind = kind;
        currentIds = ids.ToArray();
        if (indexEntity >= currentIds.Length) indexEntity = -1;
        string? id = indexEntity >= 0 ? currentIds[indexEntity] : null;
        entity = Option(body, 0, 2, 235, 42, new[] { "新規作成" }.Concat(currentIds), indexEntity + 1);
        entity.ItemSelected += n => ChooseEntity((int)n - 1);
        addEntity = Button(body, "新規", 244, 2, 76, 42, () => ChooseEntity(-1), 15);
        Text(body, "ID", 0, 60, 56, 39, 15, Muted, Bold);
        string first = kind switch { "team" => "Team", "task" => "Post", "slot" => "Slot", _ => "U" };
        entityId = Plain(body, 63, 60, 257, 39, id ?? NewId(first, currentIds));
        entityId.Editable = id == null;
        return id;
    }

    private string EntityId()
    {
        string id = entityId.Text.Trim();
        if (!FieldValidator.IsId(id)) throw new ValidationError("ID", "Invalid local ID.");
        if (indexEntity < 0 && currentIds.Contains(id)) throw new ValidationError("DUP_ID", "Duplicate.");
        return id;
    }

    private void Actions(string? id, Action<string> put, int y)
    {
        putEntity = Button(body, id == null ? "追加" : "変更を適用", 0, y, 197, 49, () => Change(() =>
        {
            string next = EntityId();
            put(next);
            if (id == null) indexEntity = currentIds.Length;
        }));
        removeEntity = Button(body, "削除", 206, y, 114, 49, () => Change(() =>
        {
            work!.Delete(currentKind, id!);
            indexEntity = -1;
        }));
        removeEntity.Disabled = id == null || currentKind == "team" && Editing.Teams.Length <= 1;
    }

    private void CellSelection()
    {
        if (editTab == 1)
        {
            int at = slotMode ? Array.FindIndex(Editing.Slots.ToArray(), s => s.Position.X == editX && s.Position.Z == editZ)
                : Array.FindIndex(Editing.Roster.ToArray(), u => u.Position.X == editX && u.Position.Z == editZ);
            if (at >= 0 && (indexEntity != -1 || Godot.Input.IsKeyPressed(Key.Shift)) && at != indexEntity) { ChooseEntity(at); return; }
            SuggestedHeight();
        }
        if (editTab == 2)
        {
            int at = Array.FindIndex(Editing.Tasks.ToArray(), t => t.X == editX && t.Z == editZ);
            if (at >= 0 && (indexEntity != -1 || Godot.Input.IsKeyPressed(Key.Shift)) && at != indexEntity) { ChooseEntity(at); return; }
        }
        destination.Text = $"配置先    X {editX}    Z {editZ}";
    }

    private void SuggestedHeight()
    {
        string layer = slotMode ? Layers[kindSelect.Selected] : editCatalog[kindSelect.Selected].Layer;
        settings["alt"].Text = FieldDomain.At(Editing.Map, Editing.Regions, layer, editX, editZ).Y.ToString();
    }

    private void UnitTools()
    {
        editorTip.Text = "Shift ＋ クリックで既存の対象を選択できます。\n複製は新しい位置を指定してから実行してください。";
        var id = slotMode ? PickEntity("slot", Editing.Slots.Select(s => s.Id)) : PickEntity("unit", Editing.Roster.Select(u => u.Id));
        var u = CurrentUnit();
        // New built-ins become part of the saved catalog only on an actual addition or change.
        // Preserve mod-owned IDs and the exact bytes of untouched legacy drafts.
        editCatalog = Editing.UnitCatalog.ToArray();
        if (!slotMode && editCatalog.Length < 128 && source.Lock.Packs.All(p => p.Id is "pf.base" or "pf.survey" or "pf.exercise" or "pf.arena"))
        {
            additionalTypes ??= library.BuiltIn("exercise").Draft.UnitCatalog.Where(t => t.NameKey.StartsWith("pf.exercise:", StringComparison.Ordinal)).ToArray();
            editCatalog = [.. editCatalog.Concat(additionalTypes.Where(t => !Editing.UnitCatalog.Any(e => e.Id == t.Id))).Take(128)];
        }
        var equipment = u?.Equipment;
        var slot = slotMode && indexEntity >= 0 ? Editing.Slots[indexEntity] : null;
        string? team = slot?.Team ?? u?.Team;
        int i = Array.FindIndex(Editing.Teams.ToArray(), t => t.Id == team);
        Text(body, "陣営", 0, 110, 155, 26, 14, Muted, Bold);
        Text(body, slotMode ? "層" : "種類", 145, 110, 146, 26, 14, Muted, Bold);
        teamSelect = Option(body, 0, 141, 135, 41, Editing.Teams.Select(t => t.Name), Math.Max(i, 0));
        kindSelect = slotMode ? Option(body, 145, 141, 175, 41, Layers.Select(FieldBoard.LayerName), Math.Max(0, Array.IndexOf(Layers, slot?.Layer)))
            : Option(body, 145, 141, 175, 41, editCatalog.Select(t => source.NameOf(t)),
                Math.Max(0, Array.FindIndex(Editing.UnitCatalog.ToArray(), t => t.Id == u?.Type)));
        Field(body, "高さ Y", "alt", u?.Position.Y ?? slot?.Position.Y ?? 0, 193, 0, 99);
        if (id == null) SuggestedHeight();
        kindSelect.ItemSelected += _ => SuggestedHeight();
        if (!slotMode)
        {
            Field(body, "通知遅延", "delay", u?.DelayTicks ?? 0, 193, 110, 100);
            Field(body, "始動 tick", "ready", u?.ReadyTick ?? 0, 193, 220, 100);
            pinned = u?.Fixed ?? false;
            void Pin()
            {
                keep.Text = pinned ? "配置固定" : "固定なし";
                Paint(keep, pinned);
            }
            keep = Button(body, "", 0, 280, 130, 39, () => { pinned = !pinned; Pin(); }, 15);
            Pin();
        }
        destination = Text(body, $"配置先    X {editX}    Z {editZ}", slotMode ? 0 : 142, 279, slotMode ? 320 : 185, 43, 14, Mint);
        Cell Location() => new(editX, Value("alt", -64, 128), editZ);
        Actions(id, key =>
        {
            var owner = Editing.Teams[teamSelect.Selected].Id;
            if (slotMode) work!.PutSlot(new(key, owner, Layers[kindSelect.Selected], Location()));
            else
            {
                var type = editCatalog[kindSelect.Selected];
                work!.PutUnit(new(key, owner, type.Id, Location(), pinned,
                    Value("delay", 0, 36000), Value("ready", 0, 36000), equipment), type);
            }
        }, 337);
        duplicate = Button(body, "駒を複製", 0, 398, 132, 43, () => Change(() =>
        {
            work!.DuplicateUnit(id!, NewId("U", currentIds), Location());
            indexEntity = currentIds.Length;
        }), 15);
        duplicate.Disabled = slotMode || id == null;
        toggleSlot = Button(body, slotMode ? "駒の編集へ" : "配置候補を編集", 141, 398, 179, 43,
            () => { slotMode = !slotMode; indexEntity = -1; EditorTab(1); }, 15);
        if (slotMode)
        {
            Text(body, "候補は自動配置で参照されます。", 0, 458, 320, 37, 14, Muted);
            return;
        }
        editorTip.Text = "装備を選んだ後、追加または変更を適用してください。\n遅延と始動は 10 tick で 1 秒です。複製は保存済みの装備を使います。";
        var cost = Text(body, "", 140, 451, 180, 61, 14, Mint, Bold);
        FieldTeam Team() => Editing.Teams[teamSelect.Selected];
        UnitType Kind() => editCatalog[kindSelect.Selected];
        int Others() => Without(Editing, Team(), u);
        void Cost()
        {
            int unit = FieldGear.BaseCost(Kind().ShapeId) + FieldGear.Cost(equipment ?? FieldGear.Default);
            int spent = Others() + unit, limit = FieldGear.Budget(Team());
            cost.Text = $"この駒   {unit} 点\n計 {spent} / {limit}";
            Tint(cost, spent > limit ? Red : Mint);
        }
        kindSelect.ItemSelected += _ => Cost();
        teamSelect.ItemSelected += _ => Cost();
        Cost();
        equipmentButton = Button(body, "装備を選択", 0, 457, 132, 43, () =>
            EquipmentDialog(entityId.Text, source.NameOf(Kind()), Kind(), Team(), Others(), equipment ?? FieldGear.Default,
                (gear, _) => { equipment = gear; Cost(); }, false), 15);
    }

    private void TaskTools()
    {
        editorTip.Text = "Shift ＋ クリックで既存の課題を選択できます。\n課題の同時成立には陣営の方針を適用します。";
        var id = PickEntity("task", Editing.Tasks.Select(t => t.Id));
        var goal = id == null ? null : Editing.Tasks[indexEntity];
        Text(body, "課題の種類", 0, 120, 155, 26, 15, Muted);
        kindSelect = Option(body, 0, 152, 153, 44, ["通常", "ボーナス"], goal?.Kind == "bonus" ? 1 : 0);
        string[] levels = ["any", .. Layers];
        Text(body, "対象の層", 166, 120, 154, 26, 15, Muted);
        levelSelect = Option(body, 166, 152, 154, 44, levels.Select(FieldBoard.LayerName), Math.Max(0, Array.IndexOf(levels, goal?.Layer)));
        Field(body, "公開 tick   /   0 で開始時", "opens", goal?.OpensAt ?? 0, 218);
        destination = Text(body, $"配置先    X {editX}    Z {editZ}", 0, 310, 320, 43, 17, Mint, Bold);
        Actions(id, key => work!.PutTask(new(key, kindSelect.Selected == 0 ? "collect" : "bonus",
            levels[levelSelect.Selected], editX, editZ, Value("opens", 0, 36000))), 383);
    }

    private void TeamTools()
    {
        editorTip.Text = "陣営は 2〜8 件です。色は # と 6 桁の16進数で指定します。\n削除後に所属先を失った駒は、一覧で確認できます。";
        var id = PickEntity("team", Editing.Teams.Select(t => t.Id));
        var t = id == null ? null : Editing.Teams[indexEntity];
        Text(body, "表示名", 0, 124, 105, 43, 15, Muted, Bold);
        teamDisplay = Plain(body, 97, 124, 223, 43, t?.Name ?? "新しい陣営");
        Text(body, "表示色", 0, 184, 105, 43, 15, Muted, Bold);
        accent = Plain(body, 98, 184, 156, 43, t?.Color ?? "#8FB778", 7);
        var swatch = Rect(body, 266, 185, 52, 41, new Color(accent.Text));
        accent.TextChanged += text => { if (FieldValidator.IsColor(text)) swatch.Color = new(text); };
        Text(body, "初期配置", 0, 255, 130, 42, 15, Muted, Bold);
        assignment = Option(body, 125, 255, 195, 42, ["手動", "ローカル LLM"], t?.Placement == "localLlm" ? 1 : 0);
        Text(body, "作戦時の入力", 0, 318, 130, 42, 15, Muted, Bold);
        phasePlan = Option(body, 125, 318, 195, 42, ["方針維持", "手動", "ローカル LLM"],
            Math.Max(0, Array.IndexOf(Plans, t?.Phase)));
        int used = id == null ? 0 : FieldGear.Spent(Editing, id);
        Text(body, $"予算   使用 {used} 点", 0, 376, 174, 40, 14, Mint, Bold);
        settings["budget"] = Plain(body, 179, 376, 141, 40,
            (t == null ? FieldGear.StandardBudget : FieldGear.Budget(t)).ToString(), 7);
        Actions(id, key => work!.PutTeam(new(key, teamDisplay.Text.Trim(), accent.Text,
            assignment.Selected == 0 ? "manual" : "localLlm", Plans[phasePlan.Selected],
            Value("budget", 0, FieldGear.MaxBudget))), 440);
    }
}
