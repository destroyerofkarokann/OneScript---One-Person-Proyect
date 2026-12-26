using System.Numerics;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Editor;

internal readonly record struct MenuItem(string Label, Action Run, bool Enabled = true);

internal sealed class MenuPopup : Popup
{
    const int Row = 22;
    readonly MenuItem[] _items;
    MenuItem[] _shown;
    readonly TextSlot? _filter;
    string _query = "";
    float _scroll;
    bool _focused;

    public MenuPopup(float x, float y, float width, IEnumerable<MenuItem> items, bool filter = false)
    {
        _items = _shown = items.ToArray();
        if (filter && _items.Length > 8) _filter = new TextSlot(t =>
        {
            _query = t;
            _scroll = 0;
            _shown = _items.Where(i => i.Label.Contains(t, StringComparison.OrdinalIgnoreCase)).ToArray();
        });
        Place(x, y, width, Math.Min(16, Math.Max(1, _items.Length)) * Row + 6 + (_filter != null ? 28 : 0));
    }

    public override void Draw()
    {
        Raylib.DrawRectangleRec(Rect, Gui.Panel);
        Raylib.DrawRectangleLinesEx(Rect, 1, Gui.Accent);
        float top = Rect.Y + 3;
        if (_filter != null)
        {
            if (!_focused) Gui.Focus(_filter, 0, "");
            _focused = true;
            Gui.TextField(_filter, 0, new Rectangle(Rect.X + 4, top + 1, Rect.Width - 8, 22), _query, live: true, hint: "Buscar...");
            top += 28;
        }
        var list = new Rectangle(Rect.X + 1, top, Rect.Width - 2, Rect.Y + Rect.Height - top - 3);
        float max = MathF.Max(0, _shown.Length * Row - list.Height);
        if (Gui.Hovered(list)) _scroll = Math.Clamp(_scroll - Raylib.GetMouseWheelMove() * Row * 3, 0, max);
        Action? run = null;
        Gui.BeginClip(list);
        for (int i = 0; i < _shown.Length; i++)
        {
            var r = new Rectangle(list.X, list.Y + i * Row - _scroll, list.Width, Row);
            if (r.Y > list.Y + list.Height || r.Y + Row < list.Y) continue;
            bool hover = _shown[i].Enabled && Gui.Hovered(r);
            if (hover) Raylib.DrawRectangleRec(r, Gui.Selected);
            Gui.Label(Gui.Fit(_shown[i].Label, r.Width - 16), r.X + 8, r.Y + 3, _shown[i].Enabled ? Gui.Text : Gui.Dim);
            if (hover && Raylib.IsMouseButtonPressed(MouseButton.Left)) run = _shown[i].Run;
        }
        Gui.EndClip();
        if (run == null) return;
        Gui.ClosePopup();
        run();
    }
}

internal sealed class PromptPopup : Popup
{
    readonly string _title;
    readonly TextSlot _slot;
    readonly string _initial;
    bool _focused;

    public PromptPopup(string title, string initial, Action<string> accept)
    {
        _title = title;
        _initial = initial;
        _slot = new TextSlot(t =>
        {
            Gui.ClosePopup();
            if (!string.IsNullOrWhiteSpace(t)) accept(t.Trim());
        });
        Place(Raylib.GetScreenWidth() / 2f - 190, Raylib.GetScreenHeight() / 3f, 380, 70);
    }

    public override void Closed()
    {
        if (Gui.IsFocused(_slot)) Gui.CancelFocus();
    }

    public override void Draw()
    {
        Raylib.DrawRectangleRec(Rect, Gui.Panel);
        Raylib.DrawRectangleLinesEx(Rect, 1, Gui.Accent);
        if (Gui.PressedAway(Rect)) Gui.CancelFocus();
        Gui.Label(_title, Rect.X + 10, Rect.Y + 8, Gui.Dim);
        if (!_focused)
        {
            Gui.Focus(_slot, 0, _initial, true);
            _focused = true;
        }
        else if (!Gui.IsFocused(_slot))
        {
            Gui.ClosePopup();
            return;
        }
        Gui.TextField(_slot, 0, new Rectangle(Rect.X + 10, Rect.Y + 34, Rect.Width - 20, 26), _initial, size: 16);
    }
}

internal sealed class ColorPopup : Popup, IEditTarget
{
    static readonly string[] Names = { "R", "G", "B", "A" };
    readonly Action<Color> _apply;
    readonly Action _done;
    readonly TextSlot _hex;
    readonly int[] _values;
    int _active = -1;

    public ColorPopup(float x, float y, Color color, Action<Color> apply, Action done)
    {
        _apply = apply;
        _done = done;
        _values = new int[] { color.R, color.G, color.B, color.A };
        _hex = new TextSlot(t =>
        {
            try
            {
                var c = JsonUtil.ParseColor(t);
                (_values[0], _values[1], _values[2], _values[3]) = (c.R, c.G, c.B, c.A);
                _apply(Current);
            }
            catch (ArgumentException ex) { Log.Warn(ex.Message); }
        });
        Place(x, y, 250, 158);
    }

    Color Current => new((byte)_values[0], (byte)_values[1], (byte)_values[2], (byte)_values[3]);

    public void Commit(int part, string text)
    {
        if (!Gui.ParseNumber(text, out float v)) return;
        _values[part] = (int)Math.Clamp(v, 0, 255);
        _apply(Current);
    }

    public override void Closed()
    {
        Gui.CommitFocus();
        _done();
    }

    public override void Draw()
    {
        Raylib.DrawRectangleRec(Rect, Gui.Panel);
        Raylib.DrawRectangleLinesEx(Rect, 1, Gui.Accent);
        if (!Raylib.IsMouseButtonDown(MouseButton.Left)) _active = -1;
        for (int i = 0; i < 4; i++)
        {
            float y = Rect.Y + 10 + i * 28;
            Gui.Label(Names[i], Rect.X + 10, y + 3, Gui.Dim);
            var bar = new Rectangle(Rect.X + 30, y, 150, 22);
            var low = Current;
            var high = Current;
            low.A = high.A = 255;
            switch (i)
            {
                case 0: low.R = 0; high.R = 255; break;
                case 1: low.G = 0; high.G = 255; break;
                case 2: low.B = 0; high.B = 255; break;
                default: low = Color.Black; high = Color.White; break;
            }
            Raylib.DrawRectangleGradientH((int)bar.X, (int)bar.Y, (int)bar.Width, (int)bar.Height, low, high);
            Raylib.DrawRectangleLinesEx(bar, 1, Gui.Border);
            float x = bar.X + _values[i] / 255f * bar.Width;
            Raylib.DrawRectangleRec(new Rectangle(x - 2, bar.Y - 2, 4, bar.Height + 4), Gui.Text);
            if (Gui.Clicked(bar)) _active = i;
            if (_active == i)
            {
                int v = (int)MathF.Round(Math.Clamp((Gui.Mouse.X - bar.X) / bar.Width, 0f, 1f) * 255);
                if (v != _values[i])
                {
                    _values[i] = v;
                    _apply(Current);
                }
            }
            Gui.TextField(this, i, new Rectangle(Rect.X + 188, y, 52, 22), _values[i].ToString());
        }
        var c = Current;
        Raylib.DrawRectangleRec(new Rectangle(Rect.X + 10, Rect.Y + 124, 60, 24), c);
        Raylib.DrawRectangleLinesEx(new Rectangle(Rect.X + 10, Rect.Y + 124, 60, 24), 1, Gui.Border);
        Gui.TextField(_hex, 0, new Rectangle(Rect.X + 78, Rect.Y + 124, 162, 24), JsonUtil.ToHex(c), size: 16);
    }
}
