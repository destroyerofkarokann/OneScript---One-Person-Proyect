using System.Globalization;
using System.Numerics;
using Raylib_cs;

namespace OneScript.Editor;

internal interface IEditTarget
{
    void Commit(int part, string text);
    void DragStart(int part) { }
    void Drag(int part, float delta) { }
    void DragEnd(int part) { }
}

internal sealed class TextSlot : IEditTarget
{
    readonly Action<string> _commit;
    public TextSlot(Action<string> commit) => _commit = commit;
    public void Commit(int part, string text) => _commit(text);
}

internal abstract class Popup
{
    public Rectangle Rect;
    public abstract void Draw();
    public virtual void Closed() { }

    protected void Place(float x, float y, float width, float height)
    {
        width = MathF.Min(width, Raylib.GetScreenWidth() - 8);
        height = MathF.Min(height, Raylib.GetScreenHeight() - 8);
        Rect = new Rectangle(
            Math.Clamp(x, 4, MathF.Max(4, Raylib.GetScreenWidth() - width - 4)),
            Math.Clamp(y, 4, MathF.Max(4, Raylib.GetScreenHeight() - height - 4)), width, height);
    }
}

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
    public static readonly Color Field = new(20, 22, 27, 255);
    public static readonly Color Faint = new(98, 104, 118, 255);

    public static bool Enabled = true;
    public static bool CodeFocus;

    static Rectangle? _clip;
    static bool _inPopup, _popupFresh;
    static Popup? _popup;

    static IEditTarget? _focus;
    static int _focusPart;
    static string _edit = "";
    static string? _original;
    static int _caret, _anchor;
    static bool _focusDrawn, _focusNext;

    static IEditTarget? _drag;
    static int _dragPart;
    static bool _dragDrawn, _dragMoved;
    static float _dragX, _dragTravel;

    public static bool HasPopup => _popup != null;
    public static bool HasFocus => _focus != null;
    public static bool WantsKeyboard => _focus != null || _popup != null || CodeFocus;

    public static void Setup()
    {
        var font = Raylib.GetFontDefault();
        Raylib.SetTextureFilter(font.Texture, TextureFilter.Bilinear);
    }

    public static Vector2 Mouse => Raylib.GetMousePosition();

    public static bool Ctrl =>
        (Raylib.IsKeyDown(KeyboardKey.LeftControl) || Raylib.IsKeyDown(KeyboardKey.RightControl)) && !Raylib.IsKeyDown(KeyboardKey.RightAlt);

    public static bool Shift => Raylib.IsKeyDown(KeyboardKey.LeftShift) || Raylib.IsKeyDown(KeyboardKey.RightShift);

    public static bool Pressed(KeyboardKey key) => Raylib.IsKeyPressed(key) || Raylib.IsKeyPressedRepeat(key);

    public static bool Hovered(Rectangle r) =>
        Enabled && (_popup == null || (_inPopup && !_popupFresh)) && Raylib.CheckCollisionPointRec(Mouse, r) &&
        (_clip is not { } c || Raylib.CheckCollisionPointRec(Mouse, c));

    public static bool PressedAway(Rectangle r) =>
        !(_inPopup && _popupFresh) && Raylib.IsMouseButtonPressed(MouseButton.Left) && !Raylib.CheckCollisionPointRec(Mouse, r);

    public static bool Clicked(Rectangle r) => Hovered(r) && Raylib.IsMouseButtonPressed(MouseButton.Left);

    public static bool RightClicked(Rectangle r) => Hovered(r) && Raylib.IsMouseButtonPressed(MouseButton.Right);

    public static void BeginClip(Rectangle r)
    {
        _clip = r;
        Raylib.BeginScissorMode((int)r.X, (int)r.Y, Math.Max(0, (int)r.Width), Math.Max(0, (int)r.Height));
    }

    public static void EndClip()
    {
        _clip = null;
        Raylib.EndScissorMode();
    }

    public static bool Button(Rectangle r, string label, bool active = false, Color? activeColor = null, bool enabled = true, int size = FontSize)
    {
        bool hover = enabled && Hovered(r);
        var bg = active ? activeColor ?? Selected : hover ? Hover : Header;
        Raylib.DrawRectangleRec(r, bg);
        Raylib.DrawRectangleLinesEx(r, 1, Border);
        int w = Raylib.MeasureText(label, size);
        Raylib.DrawText(label, (int)(r.X + (r.Width - w) / 2), (int)(r.Y + (r.Height - size) / 2), size, enabled ? Text : Faint);
        return hover && Raylib.IsMouseButtonPressed(MouseButton.Left);
    }

    public static bool Checkbox(Rectangle r, bool value)
    {
        bool hover = Hovered(r);
        Raylib.DrawRectangleRec(r, value ? Selected : hover ? Hover : Field);
        Raylib.DrawRectangleLinesEx(r, 1, Border);
        if (value)
        {
            Raylib.DrawLineEx(new Vector2(r.X + 4, r.Y + r.Height * 0.5f), new Vector2(r.X + r.Width * 0.42f, r.Y + r.Height - 5), 2, Text);
            Raylib.DrawLineEx(new Vector2(r.X + r.Width * 0.42f, r.Y + r.Height - 5), new Vector2(r.X + r.Width - 4, r.Y + 4), 2, Text);
        }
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

    public static void Open(Popup popup)
    {
        ClosePopup();
        _popup = popup;
        _popupFresh = true;
    }

    public static void ClosePopup()
    {
        var old = _popup;
        _popup = null;
        old?.Closed();
    }

    public static void BeginFrame()
    {
        _focusDrawn = false;
        _dragDrawn = false;
    }

    public static void EndFrame()
    {
        if (_popup is { } popup)
        {
            _inPopup = true;
            try { popup.Draw(); }
            finally { _inPopup = false; }
            bool outside = Raylib.IsMouseButtonPressed(MouseButton.Left) && !Raylib.CheckCollisionPointRec(Mouse, popup.Rect);
            if (_popup == popup && !_popupFresh && (outside || (_focus == null && Raylib.IsKeyPressed(KeyboardKey.Escape)))) ClosePopup();
            _popupFresh = false;
        }
        if (_focus != null && !_focusDrawn) CommitFocus();
        if (_drag != null && !_dragDrawn) StopDrag();
        _focusNext = false;
    }

    public static bool IsFocused(IEditTarget target, int part = 0) => ReferenceEquals(_focus, target) && _focusPart == part;

    public static void Focus(IEditTarget target, int part, string text, bool always = false)
    {
        CommitFocus();
        CodeFocus = false;
        _focus = target;
        _focusPart = part;
        _edit = text;
        _original = always ? null : text;
        _caret = text.Length;
        _anchor = 0;
        _focusDrawn = true;
        while (Raylib.GetCharPressed() > 0) { }
    }

    public static void CommitFocus()
    {
        if (_focus is not { } target) return;
        _focus = null;
        if (_edit != _original) target.Commit(_focusPart, _edit);
    }

    public static void CancelFocus() => _focus = null;

    static void StopDrag()
    {
        var target = _drag;
        _drag = null;
        if (_dragMoved) target?.DragEnd(_dragPart);
    }

    public static void TextField(IEditTarget target, int part, Rectangle r, string display, bool numeric = false, bool live = false, string hint = "", int size = 14)
    {
        bool focused = IsFocused(target, part), arrived = false;
        if (!focused && _focusNext)
        {
            _focusNext = false;
            Focus(target, part, display);
            focused = arrived = true;
        }
        bool hover = Hovered(r);
        Raylib.DrawRectangleRec(r, focused ? Background : hover ? Hover : Field);
        Raylib.DrawRectangleLinesEx(r, 1, focused ? Accent : Border);
        float ty = r.Y + (r.Height - size) / 2;

        if (!focused)
        {
            if (display.Length == 0 && hint.Length > 0) Label(Fit(hint, r.Width - 8, size), r.X + 5, ty, Faint, size);
            else Label(Fit(display, r.Width - 8, size), r.X + 5, ty, Text, size);
            if (hover && Raylib.IsMouseButtonPressed(MouseButton.Left))
            {
                if (numeric)
                {
                    StopDrag();
                    _drag = target;
                    _dragPart = part;
                    _dragMoved = false;
                    _dragX = Mouse.X;
                    _dragTravel = 0;
                }
                else Focus(target, part, display);
            }
            if (ReferenceEquals(_drag, target) && _dragPart == part)
            {
                _dragDrawn = true;
                float step = Mouse.X - _dragX;
                _dragX = Mouse.X;
                _dragTravel += MathF.Abs(step);
                if (!_dragMoved && _dragTravel > 3)
                {
                    CommitFocus();
                    _dragMoved = true;
                    target.DragStart(part);
                }
                if (_dragMoved && step != 0) target.Drag(part, step * (Shift ? 0.1f : 1f));
                if (!Raylib.IsMouseButtonDown(MouseButton.Left))
                {
                    bool click = !_dragMoved;
                    StopDrag();
                    if (click) Focus(target, part, display);
                }
            }
            return;
        }

        _focusDrawn = true;
        string before = _edit;
        bool cancel = false, tab = false;
        bool commit = !arrived && EditKeys(numeric, out cancel, out tab);
        if (PressedAway(r)) commit = true;
        else if (Clicked(r)) _caret = _anchor = IndexAt(Mouse.X - r.X - 5, size);

        float caretX = Raylib.MeasureText(_edit[.._caret], size);
        float shift = MathF.Max(0, caretX - (r.Width - 12));
        if (_caret != _anchor)
        {
            float a = Raylib.MeasureText(_edit[..Math.Min(_caret, _anchor)], size), b = Raylib.MeasureText(_edit[..Math.Max(_caret, _anchor)], size);
            float left = MathF.Max(r.X + 2, r.X + 5 + a - shift), right = MathF.Min(r.X + r.Width - 2, r.X + 5 + b - shift);
            Raylib.DrawRectangleRec(new Rectangle(left, r.Y + 2, right - left, r.Height - 4), Selected);
        }
        int first = 0;
        while (first < _edit.Length && shift > 0 && Raylib.MeasureText(_edit[..first], size) < shift) first++;
        Label(Fit(_edit[first..], r.Width - 6, size), r.X + 5, ty, Text, size);
        if (Raylib.GetTime() % 1.0 < 0.6) Raylib.DrawRectangle((int)(r.X + 5 + caretX - shift), (int)r.Y + 3, 1, (int)r.Height - 6, Accent);

        if (cancel)
        {
            _focus = null;
            if (live && _original != null && _original != _edit) target.Commit(part, _original);
            return;
        }
        if (live && before != _edit)
        {
            target.Commit(part, _edit);
            _original = _edit;
        }
        if (!commit) return;
        CommitFocus();
        _focusNext = tab;
    }

    static int IndexAt(float x, int size)
    {
        int best = 0;
        float bestDist = float.MaxValue;
        for (int i = 0; i <= _edit.Length; i++)
        {
            float d = MathF.Abs(Raylib.MeasureText(_edit[..i], size) - x);
            if (d >= bestDist) continue;
            bestDist = d;
            best = i;
        }
        return best;
    }

    static void Insert(string text)
    {
        int a = Math.Min(_caret, _anchor), b = Math.Max(_caret, _anchor);
        _edit = _edit[..a] + text + _edit[b..];
        _caret = _anchor = a + text.Length;
    }

    static bool EditKeys(bool numeric, out bool cancel, out bool tab)
    {
        cancel = Raylib.IsKeyPressed(KeyboardKey.Escape);
        tab = Raylib.IsKeyPressed(KeyboardKey.Tab);
        for (int c = Raylib.GetCharPressed(); c > 0; c = Raylib.GetCharPressed())
            if (!Ctrl && c >= 32 && c != 127 && c < 0x10000 && (!numeric || char.IsDigit((char)c) || (char)c is '-' or '.' or ',' or 'e' or 'E' or '+')) Insert(((char)c).ToString());
        if (Ctrl)
        {
            if (Pressed(KeyboardKey.A)) (_anchor, _caret) = (0, _edit.Length);
            int a = Math.Min(_caret, _anchor), b = Math.Max(_caret, _anchor);
            if (b > a && Pressed(KeyboardKey.C)) Raylib.SetClipboardText(_edit[a..b]);
            if (b > a && Pressed(KeyboardKey.X))
            {
                Raylib.SetClipboardText(_edit[a..b]);
                Insert("");
            }
            if (Pressed(KeyboardKey.V)) Insert((Raylib.GetClipboardText_() ?? "").Replace("\r", "").Replace("\n", " "));
        }
        if (Pressed(KeyboardKey.Backspace))
        {
            if (_caret == _anchor && _caret > 0) _anchor = _caret - 1;
            Insert("");
        }
        if (Pressed(KeyboardKey.Delete))
        {
            if (_caret == _anchor && _caret < _edit.Length) _anchor = _caret + 1;
            Insert("");
        }
        int move = _caret;
        if (Pressed(KeyboardKey.Left)) move = Math.Max(0, _caret - 1);
        if (Pressed(KeyboardKey.Right)) move = Math.Min(_edit.Length, _caret + 1);
        if (Pressed(KeyboardKey.Home)) move = 0;
        if (Pressed(KeyboardKey.End)) move = _edit.Length;
        if (move != _caret || Pressed(KeyboardKey.Left) || Pressed(KeyboardKey.Right))
        {
            _caret = move;
            if (!Shift) _anchor = _caret;
        }
        return tab || Raylib.IsKeyPressed(KeyboardKey.Enter) || Raylib.IsKeyPressed(KeyboardKey.KpEnter);
    }

    public static bool ParseNumber(string text, out float value) =>
        float.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    public static string Number(float v) => (MathF.Abs(v) < 0.000005f ? 0f : v).ToString(MathF.Abs(v) is > 0 and < 0.01f ? "0.#####" : "0.###", CultureInfo.InvariantCulture);
}
