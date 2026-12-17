using Godot;
using Parallax.Core.Operations;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class OperationEditor
{
    private enum EditMode { Replace, Root, Child }
    private EditMode edit;
    private readonly record struct Socket(Mount Mount, Mount? Parent, int Depth);
    private string? mountId;
    private string family = "";
    private Node gearPanel = null!;
    private int quantity = 1;

    private void BuildMounts(Node panel) => gearPanel = panel;

    private static IEnumerable<Socket> Slots(Mount[] items, Mount? parent = null, int depth = 0)
    {
        foreach (var item in items)
        {
            yield return new(item, parent, depth);
            foreach (var nested in Slots(item.Children, item, depth + 1)) yield return nested;
        }
    }

    // Equal parts are separate instances. A change to one subtree never changes its siblings.
    private static Mount[] Modify(Mount[] list, string id, Mount? replacement)
    {
        List<Mount> result = [];
        foreach (var m in list)
        {
            if (m.Id == id)
            {
                if (replacement != null) result.Add(replacement);
            }
            else result.Add(m.Children.Length == 0 ? m : m with { Children = Modify(m.Children, id, replacement) });
        }
        return [.. result];
    }

    private void DrawMounts(bool preserveQuantity = false)
    {
        ClearRows(gearPanel);
        var slots = Slots(Current.Gear).ToList();
        int selected = slots.FindIndex(s => s.Mount.Id == mountId);
        if (selected < 0) selected = slots.Count == 0 ? -1 : 0;
        Mount? current = selected < 0 ? null : slots[selected].Mount;
        mountId = current?.Id;
        if (current == null) edit = EditMode.Root;
        bool canNest = current != null && Catalog.Choices(Current.Kind, current.Part).Length > 0;
        if (edit == EditMode.Child && !canNest) edit = EditMode.Replace;
        string? parentPart = edit switch
        {
            EditMode.Child => current!.Part,
            EditMode.Replace => slots[selected].Parent?.Part,
            _ => null
        };
        string[] families = Catalog.Choices(Current.Kind, parentPart);
        if (!families.Contains(family))
            family = edit == EditMode.Replace ? Catalog.Get(current!.Part).Family : families[0];
        if (!preserveQuantity)
            quantity = edit == EditMode.Replace && family == Catalog.Get(current!.Part).Family ? current.Count : 1;

        Text(gearPanel, $"装備    /    {slots.Count} 点", 15, 11, 185, 39, 19, Paper, Bold);
        KeyPad(gearPanel, "標準に戻す", 207, 13, 122, 34, () => Guard(() => Equip(Catalog.Default(Current.Kind))));
        KeyPad(gearPanel, "取り外す", 337, 13, 143, 34, () => Guard(() =>
        {
            if (current != null) Equip(Modify(Current.Gear, current.Id, null));
        }), help: "選択中の部品と子部品をすべて取り外します。").Disabled = current == null;

        var scroller = Add(gearPanel, new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled },
            16, 57, 464, 241);
        var tree = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        tree.AddThemeConstantOverride("separation", 3);
        scroller.AddChild(tree);
        if (current == null) Text(tree, "装備はありません。本体に追加できます。", 0, 0, 430, 40, 15, Subtle);
        Button? focus = null;
        foreach (var item in slots)
        {
            Mount mount = item.Mount;
            var part = Catalog.Get(mount.Part);
            bool active = mount == current;
            var key = KeyPad(tree, "", 0, 0, 438, 30, () =>
            {
                mountId = mount.Id;
                edit = EditMode.Replace;
                family = "";
                DrawMounts();
            }, active ? Accent : Black, help: mount.Id + "   /   " + part.Name);
            if (active) focus = key;
            key.CustomMinimumSize = new(0, 30);
            var color = active ? Black : Paper;
            Text(key, (item.Depth > 0 ? "└  " : "") + part.Name, 10 + item.Depth * 17, 0, 234, 30, 14, color);
            Text(key, Short(mount.Id, 6), 282, 0, 58, 30, 12, active ? Black : Subtle, Mono);
            Text(key, $"×{mount.Count}", 336, 0, 36, 30, 13, color, Mono);
            Text(key, $"{part.Price * mount.Count:N0}", 368, 0, 67, 30, 14, color, Mono, Right);
        }
        if (focus != null)
            scroller.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, focus);

        void Tab(int x, int width, string label, EditMode mode, bool disabled)
        {
            var key = KeyPad(gearPanel, label, x, 310, width, 36, () =>
            {
                edit = mode;
                family = "";
                DrawMounts();
            }, mode == edit ? Accent : null);
            key.Disabled = disabled;
        }
        Tab(16, 124, "交換", EditMode.Replace, current == null);
        Tab(148, 162, "子部品を追加", EditMode.Child, !canNest);
        Tab(318, 162, "本体に追加", EditMode.Root, false);

        Options(gearPanel, 16, 357, 264, families.Select(Catalog.FamilyName), Array.IndexOf(families, family), i =>
        {
            family = families[i];
            Callable.From(() => { if (IsInsideTree()) DrawMounts(); }).CallDeferred();
        });
        bool stack = Catalog.Stackable(family);
        Text(gearPanel, "個数", 294, 357, 44, 40, 14, Subtle);
        KeyPad(gearPanel, "−", 339, 357, 41, 40, () => { quantity--; DrawMounts(true); }).Disabled = !stack || quantity <= 1;
        Text(gearPanel, quantity.ToString(), 380, 357, 57, 40, 17, Paper, Mono, Center);
        KeyPad(gearPanel, "+", 439, 357, 41, 40, () => { quantity++; DrawMounts(true); }).Disabled = !stack || quantity >= 99;

        Text(gearPanel, "型を選んで反映", 18, 409, 142, 25, 14, Subtle);
        Text(gearPanel, "性能", 166, 409, 49, 25, 14, Subtle, align: Right);
        Text(gearPanel, "容量", 225, 409, 49, 25, 14, Subtle, align: Right);
        Text(gearPanel, "重量", 284, 409, 49, 25, 14, Subtle, align: Right);
        Text(gearPanel, "価格", 343, 409, 49, 25, 14, Subtle, align: Right);
        Text(gearPanel, "差額", 400, 409, 70, 25, 14, Subtle, align: Right);

        int serial = 1;
        while (slots.Any(m => m.Mount.Id == $"m{serial}")) serial++;
        int row = 0;
        int before = ProfileOf(Current.Kind, Current.Gear).Cost;
        int budgetLeft = draft.Budget - Formation.Cost(draft, Current.Team);
        foreach (var part in Catalog.Parts.Where(x => x.Family == family))
        {
            int y = 439 + row++ * 39;
            Mount add = new($"m{serial}", part.Id, quantity, []);
            var changed = edit switch
            {
                EditMode.Root => [.. Current.Gear, add],
                EditMode.Child => Modify(Current.Gear, current!.Id, current with { Children = [.. current.Children, add] }),
                _ => Modify(Current.Gear, current!.Id, current with { Part = part.Id, Count = quantity })
            };
            int? delta = null;
            string hint;
            try
            {
                var stats = ProfileOf(Current.Kind, changed);
                delta = stats.Cost - before;
                hint = delta > budgetLeft ? "予算を超過します。" :
                    $"交換後の合計 {stats.Cost:N0} pt    重量 {stats.Weight} / {stats.Capacity}    残弾 {stats.Ammo}    通知遅延 {stats.Delay} tick";
            }
            catch (ArgumentException)
            {
                hint = "積載量または装備枠の上限を超えています。交換時は子部品の互換性も確認してください。";
            }
            bool chosen = edit == EditMode.Replace && current!.Part == part.Id && current.Count == quantity;
            bool valid = delta != null && delta <= budgetLeft;
            var key = KeyPad(gearPanel, "", 16, y, 464, 35, () => Guard(() =>
            {
                int anchor = index;
                string? editedId = edit == EditMode.Replace ? mountId : add.Id;
                Equip(changed);
                if (index != anchor) return;
                mountId = editedId;
                family = "";
                edit = EditMode.Replace;
                DrawMounts();
            }), chosen ? Accent : null, help: hint);
            key.Disabled = !valid;
            var fg = chosen ? Black : valid ? Paper : Subtle;
            Text(key, part.Name.Split('・')[^1], 11, 0, 143, 35, 15, fg, Bold);
            Text(key, part.Power.ToString(), 150, 0, 49, 35, 15, fg, Mono, Right);
            Text(key, part.Capacity.ToString(), 209, 0, 49, 35, 15, fg, Mono, Right);
            Text(key, (part.Weight * quantity).ToString(), 260, 0, 57, 35, 15, fg, Mono, Right);
            Text(key, (part.Price * quantity).ToString(), 317, 0, 59, 35, 15, fg, Mono, Right);
            Text(key, delta?.ToString("+0;-0;0") ?? "不可", 388, 0, 66, 35, 15, valid ? fg : Red, Mono, Right);
        }
        Text(gearPanel, "性能・容量は単品、重量と価格は指定個数の合計です。", 18, 641, 462, 28, 14, Subtle);
    }
}
