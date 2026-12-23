using System.Numerics;
using Raylib_cs;

namespace OneScript.Editor;

internal static class Gui
{
    public const int FontSize = 16;
    public static readonly Color Background = new(18, 19, 23, 255);
    public static readonly Color Panel = new(28, 30, 36, 255);
    public static readonly Color Header = new(36, 39, 46, 255);
    public static readonly Color Border = new(52, 56, 66, 255);
    public static readonly Color Hover = new(48, 53, 64, 255);
    public static readonly Color Selected = new(52, 92, 170, 255);
    public static readonly Color Accent = new(86, 148, 255, 255);
    public static readonly Color Play = new(70, 170, 100, 255);
    public static readonly Color Stop = new(200, 80, 80, 255);
    public static readonly Color Text = new(222, 225, 232, 255);
    public static readonly Color Dim = new(140, 146, 158, 255);
    public static readonly Color Warn = new(240, 190, 80, 255);
    public static readonly Color Error = new(240, 96, 96, 255);

    public static bool Enabled = true;

    public static void Setup()
    {
        var font = Raylib.GetFontDefault();
        Raylib.SetTextureFilter(font.Texture, TextureFilter.Bilinear);
    }

    public static Vector2 Mouse => Raylib.GetMousePosition();

    public static bool Hovered(Rectangle r) => Enabled && Raylib.CheckCollisionPointRec(Mouse, r);

    public static bool Clicked(Rectangle r) => Hovered(r) && Raylib.IsMouseButtonPressed(MouseButton.Left);

    public static bool Button(Rectangle r, string label, bool active = false, Color? activeColor = null)
    {
        bool hover = Hovered(r);
        var bg = active ? activeColor ?? Selected : hover ? Hover : Header;
        Raylib.DrawRectangleRec(r, bg);
        Raylib.DrawRectangleLinesEx(r, 1, Border);
        int w = Raylib.MeasureText(label, FontSize);
        Raylib.DrawText(label, (int)(r.X + (r.Width - w) / 2), (int)(r.Y + (r.Height - FontSize) / 2), FontSize, Text);
        return hover && Raylib.IsMouseButtonPressed(MouseButton.Left);
    }

    public static void PanelBox(Rectangle r, string title)
    {
        Raylib.DrawRectangleRec(r, Panel);
        Raylib.DrawRectangle((int)r.X, (int)r.Y, (int)r.Width, 24, Header);
        Raylib.DrawText(title, (int)r.X + 8, (int)r.Y + 4, FontSize, Dim);
        Raylib.DrawRectangleLinesEx(r, 1, Border);
    }

    public static void Label(string text, float x, float y, Color? color = null, int size = FontSize) =>
        Raylib.DrawText(text, (int)x, (int)y, size, color ?? Text);

    public static string Fit(string text, float width, int size = FontSize)
    {
        if (Raylib.MeasureText(text, size) <= width) return text;
        for (int n = text.Length - 1; n > 0; n--)
        {
            string t = text[..n] + "..";
            if (Raylib.MeasureText(t, size) <= width) return t;
        }
        return "";
    }
}
