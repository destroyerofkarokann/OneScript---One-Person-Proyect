using OneScript.Core;
using Raylib_cs;

namespace OneScript.Editor;

public sealed class ConsolePanel
{
    const int Row = 19;
    static readonly string[] Names = { "Info", "Avisos", "Errores", "MCP" };

    readonly EditorUI _editor;
    readonly bool[] _show = { true, true, true, true };
    readonly int[] _counts = new int[4];
    readonly string[] _labels = new string[4];
    readonly List<(LogEntry Entry, string Text)> _lines = new();
    long _version = -1, _from;
    float _scroll, _width;
    bool _stick = true;

    public ConsolePanel(EditorUI editor) => _editor = editor;

    static Color ColorOf(LogLevel level) => level switch
    {
        LogLevel.Error => Gui.Error,
        LogLevel.Warn => Gui.Warn,
        LogLevel.Mcp => new Color(150, 200, 170, 255),
        _ => Gui.Text
    };

    void Refresh(float width)
    {
        long last = Log.LastId;
        if (last == _version && width == _width) return;
        _version = last;
        _width = width;
        _lines.Clear();
        Array.Clear(_counts);
        foreach (var e in Log.Since(_from, null, 0))
        {
            _counts[(int)e.Level]++;
            if (_show[(int)e.Level]) _lines.Add((e, ""));
        }
        for (int i = 0; i < 4; i++) _labels[i] = $"{Names[i]} {_counts[i]}";
    }

    public void Draw(Rectangle r)
    {
        Refresh(r.Width);
        Gui.PanelBox(r, "Consola");
        float x = r.X + 84;
        for (int i = 0; i < 4; i++)
        {
            if (Gui.Button(new Rectangle(x, r.Y + 2, 84, 20), _labels[i], _show[i], Gui.Hover, size: 14))
            {
                _show[i] = !_show[i];
                _version = -1;
            }
            x += 88;
        }
        if (Gui.Button(new Rectangle(r.X + r.Width - 74, r.Y + 2, 70, 20), "Limpiar", size: 14))
        {
            _from = Log.LastId;
            _version = -1;
        }

        var content = new Rectangle(r.X + 1, r.Y + 26, r.Width - 2, r.Height - 28);
        float max = MathF.Max(0, _lines.Count * Row + 4 - content.Height);
        if (Gui.Hovered(content) && Raylib.GetMouseWheelMove() is var wheel && wheel != 0)
        {
            _scroll = Math.Clamp(_scroll - wheel * Row * 3, 0, max);
            _stick = _scroll >= max - 1;
        }
        if (_stick) _scroll = max;
        _scroll = Math.Clamp(_scroll, 0, max);

        Gui.BeginClip(content);
        int first = Math.Max(0, (int)(_scroll / Row)), last = Math.Min(_lines.Count - 1, (int)((_scroll + content.Height) / Row));
        for (int i = first; i <= last; i++)
        {
            var (entry, text) = _lines[i];
            if (text.Length == 0)
            {
                text = Gui.Fit($"{entry.Time:HH:mm:ss}  {entry.Message.ReplaceLineEndings(" ")}", content.Width - 20, 14);
                _lines[i] = (entry, text);
            }
            var row = new Rectangle(content.X, content.Y + 3 + i * Row - _scroll, content.Width, Row);
            bool hover = Gui.Hovered(row);
            if (hover) Raylib.DrawRectangleRec(row, Gui.Header);
            Gui.Label(text, row.X + 9, row.Y + 2, ColorOf(entry.Level), 14);
            if (!hover) continue;
            if (entry.File.Length > 0) Raylib.DrawLine((int)row.X + 9, (int)row.Y + 17, (int)row.X + 9 + Raylib.MeasureText(text, 14), (int)row.Y + 17, ColorOf(entry.Level));
            if (Raylib.IsMouseButtonPressed(MouseButton.Left) && entry.File.Length > 0) EditorUI.Try(() => _editor.OpenAt(entry.File, entry.Line));
            if (Raylib.IsMouseButtonPressed(MouseButton.Right)) Raylib.SetClipboardText(entry.Message);
        }
        Gui.EndClip();
    }
}
