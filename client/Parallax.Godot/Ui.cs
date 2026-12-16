using Godot;

namespace Parallax.Client;

internal static class Ui
{
    // Menus use a 1440 x 900 safe area. The spectator view can extend to every edge.
    internal static Rect2 SpectatorRect(Viewport screen)
    {
        var size = screen.GetVisibleRect().Size;
        return new Rect2(((new Vector2(1440, 900) - size) * .5f).Ceil(), size);
    }

    internal static readonly Color Ink = new("111511");
    internal static readonly Color Surface = new("1c231f");
    internal static readonly Color Tile = new("2b332f");
    internal static readonly Color Line = new("414a42");
    internal static readonly Color Muted = new("b5bcb4");
    internal static readonly Color White = new("f3f3e9");
    internal static readonly Color Mint = new("d0dc88");
    internal static readonly Color Gold = new("ffcf65");
    internal static readonly Color Red = new("ff9187");
    internal static readonly Color Selected = new("3b4228");

    internal static readonly Font Normal = Face(false);
    internal static readonly Font Bold = Face(true);
    internal static readonly Font Mono = new SystemFont { FontNames = ["Consolas", "DejaVu Sans Mono", "Noto Sans Mono"] };
    private static Font Face(bool heavy) => new SystemFont
    {
        FontNames = ["Inter", "Segoe UI", "DejaVu Sans", "Noto Sans CJK JP", "Yu Gothic UI", "Meiryo"],
        FontWeight = heavy ? 700 : 400,
        Fallbacks = [GD.Load<Font>("res://fonts/NotoSansJP-Subset-" + (heavy ? "Bold" : "Regular") + ".otf")]
    };

    internal static T Add<T>(Node parent, T node, float x, float y, float w, float h) where T : Control
    {
        parent.AddChild(node);
        node.Position = new(x, y);
        node.Size = new(w, h);
        return node;
    }

    internal static StyleBoxFlat Style(Color color, Color? stroke = null, int radius = 4)
    {
        var style = new StyleBoxFlat { BgColor = color, AntiAliasing = true };
        style.SetCornerRadiusAll(radius);
        if (stroke.HasValue)
        {
            style.BorderColor = stroke.Value;
            style.SetBorderWidthAll(1);
        }
        return style;
    }

    internal static Panel Card(Node parent, float x, float y, float w, float h, Color color, Color? stroke = null, int radius = 5)
    {
        var panel = Add(parent, new Panel { MouseFilter = Control.MouseFilterEnum.Ignore }, x, y, w, h);
        panel.AddThemeStyleboxOverride("panel", Style(color, stroke, radius));
        return panel;
    }

    internal static ColorRect Rect(Node parent, float x, float y, float w, float h, Color color) =>
        Add(parent, new ColorRect { Color = color, MouseFilter = Control.MouseFilterEnum.Ignore }, x, y, w, h);

    internal static Label Text(Node parent, string text, float x, float y, float w, float h, int size = 16,
        Color? color = null, Font? font = null, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var label = new Label
        {
            Text = text, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = align,
            ClipText = true, MouseFilter = Control.MouseFilterEnum.Ignore
        };
        label.AddThemeFontOverride("font", font ?? Normal);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color ?? White);
        return Add(parent, label, x, y, w, h);
    }

    internal static void Tint(Label label, Color color) => label.AddThemeColorOverride("font_color", color);

    internal static Button Button(Node parent, string text, float x, float y, float w, float h,
        Action pressed, int size = 16, bool primary = false, string tooltip = "")
    {
        var button = new Button
        {
            Text = text, ClipText = true, FocusMode = Control.FocusModeEnum.None, TooltipText = tooltip,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand
        };
        button.AddThemeFontOverride("font", Bold);
        button.AddThemeFontSizeOverride("font_size", size);
        button.AddThemeColorOverride("font_disabled_color", new Color("657d92"));
        button.AddThemeStyleboxOverride("disabled", Style(Ink, Line));
        Paint(button, false, primary);
        button.Pressed += pressed;
        return Add(parent, button, x, y, w, h);
    }

    internal static void Paint(Button button, bool selected = false, bool primary = false)
    {
        Color normal = primary ? Mint : selected ? Selected : Tile;
        Color fg = primary ? Ink : selected ? Mint : White;
        button.AddThemeColorOverride("font_color", fg);
        button.AddThemeColorOverride("font_pressed_color", fg);
        button.AddThemeColorOverride("font_hover_color", primary ? Ink : Mint);
        button.AddThemeStyleboxOverride("normal", Style(normal, selected ? Mint : null));
        button.AddThemeStyleboxOverride("hover", Style(normal.Lightened(.11f), primary ? null : Mint));
        button.AddThemeStyleboxOverride("pressed", Style(normal.Darkened(.16f), Mint));
    }

    internal static LineEdit Input(Node parent, float x, float y, float w, float h)
    {
        var field = new LineEdit
        {
            Alignment = HorizontalAlignment.Center, SelectAllOnFocus = true, MaxLength = 4
        };
        field.AddThemeStyleboxOverride("normal", Style(Ink, Line));
        field.AddThemeStyleboxOverride("focus", Style(Ink, Mint));
        field.AddThemeStyleboxOverride("read_only", Style(Tile));
        field.AddThemeColorOverride("font_color", White);
        field.AddThemeFontOverride("font", Mono);
        field.AddThemeFontSizeOverride("font_size", 20);
        field.AddThemeConstantOverride("minimum_character_width", 2);
        return Add(parent, field, x, y, w, h);
    }

    internal static Color TeamColor(Parallax.App.Palette palette, string team) =>
        new(team == "A" ? palette.TeamA : palette.TeamB);

    internal static string Short(string s, int max = 16) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
