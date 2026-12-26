using System.Numerics;
using System.Text;
using OneScript.Core;
using OneScript.Scripting;
using Raylib_cs;

namespace OneScript.Editor;

public sealed class CodeDocument
{
    public required string Rel { get; init; }
    public required string Full { get; init; }
    public CodeLanguage Language { get; init; }
    public TextBuffer Buffer { get; } = new();
    public float ScrollX, ScrollY;
    public DateTime DiskTime;
    public bool Conflict;
    internal int[] States = Array.Empty<int>();
    internal int StatesVersion = -1;
    internal string Title = "";
    internal bool TitleDirty;
    internal int Widest;
}

public sealed class CodeEditorPanel
{
    public const int TabHeight = 26;
    const int LineHeight = 19;
    const int GlyphSize = 16;
    const long MaxFile = 4 * 1024 * 1024;

    static readonly string[] Extensions = { ".cs", ".json", ".glsl", ".vert", ".frag", ".vs", ".fs", ".txt", ".md", ".csv", ".mtl" };
    static readonly UTF8Encoding Strict = new(false, true);

    readonly Engine _engine;
    readonly ScriptHost? _scripts;
    readonly List<CodeDocument> _docs = new();
    readonly List<Token> _tokens = new();
    readonly TextSlot _findSlot;
    string _find = "";
    bool _finding, _findFocus;
    bool _selecting, _reveal;
    double _diskCheck, _lastClick;
    TextPos _lastClickAt;
    Font _font;
    bool _fontLoaded;
    float _cell = 9;

    public CodeEditorPanel(Engine engine, ScriptHost? scripts)
    {
        _engine = engine;
        _scripts = scripts;
        _findSlot = new TextSlot(t =>
        {
            _find = t;
            if (Active?.Buffer.Find(t, false) == true) _reveal = true;
        });
        LoadFont();
    }

    public IReadOnlyList<CodeDocument> Documents => _docs;
    public CodeDocument? Active { get; private set; }
    public bool Split;
    public bool Visible => Active != null;
    public bool AnyDirty => _docs.Any(d => d.Buffer.Dirty);

    public static bool CanOpen(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    void LoadFont()
    {
        string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        string? file = new[] { "consola.ttf", "cascadiamono.ttf", "lucon.ttf", "cour.ttf" }.Select(f => Path.Combine(fonts, f)).FirstOrDefault(File.Exists);
        if (file == null) return;
        var glyphs = Enumerable.Range(32, 95).Concat(Enumerable.Range(160, 224)).Concat(new[] { 0x2013, 0x2014, 0x2018, 0x2019, 0x201C, 0x201D, 0x2022, 0x2026, 0x20AC, 0x2190, 0x2191, 0x2192, 0x2193 }).ToArray();
        Raylib.SetTraceLogLevel(TraceLogLevel.Error);
        _font = Raylib.LoadFontEx(file, GlyphSize, glyphs, glyphs.Length);
        Raylib.SetTraceLogLevel(TraceLogLevel.Warning);
        _fontLoaded = _font.GlyphCount > 0 && _font.Texture.Id != 0;
        if (_fontLoaded) _cell = MathF.Max(6, MathF.Round(Raylib.MeasureTextEx(_font, "M", GlyphSize, 0).X));
    }

    public CodeDocument Open(string rel, int line = 0, int column = 0)
    {
        string full = _engine.Paths.Resolve(rel);
        rel = _engine.Paths.Relative(full);
        var doc = _docs.Find(d => d.Full.Equals(full, StringComparison.OrdinalIgnoreCase));
        if (doc == null)
        {
            if (!CanOpen(full)) throw new ArgumentException($"'{rel}' no es un archivo de texto editable");
            doc = new CodeDocument { Rel = rel, Full = full, Language = CodeHighlighter.LanguageOf(full) };
            Reload(doc);
            _docs.Add(doc);
        }
        Activate(doc);
        if (line > 0)
        {
            doc.Buffer.MoveTo(new TextPos(line - 1, Math.Max(0, column - 1)));
            _reveal = true;
        }
        return doc;
    }

    public void Activate(CodeDocument? doc)
    {
        Active = doc;
        Gui.CommitFocus();
        Gui.CodeFocus = doc != null;
        _selecting = false;
    }

    static void Reload(CodeDocument doc)
    {
        var info = new FileInfo(doc.Full);
        if (!info.Exists) throw new FileNotFoundException($"No existe {doc.Rel}");
        if (info.Length > MaxFile) throw new InvalidDataException($"{doc.Rel} es demasiado grande para el editor");
        string text;
        try { text = Strict.GetString(File.ReadAllBytes(doc.Full)); }
        catch (DecoderFallbackException) { throw new InvalidDataException($"{doc.Rel} no es texto UTF-8"); }
        if (text.Contains('\0')) throw new InvalidDataException($"{doc.Rel} es un archivo binario");
        doc.Buffer.Load(text);
        doc.DiskTime = info.LastWriteTimeUtc;
        doc.Conflict = false;
    }

    public bool Save(CodeDocument doc)
    {
        CheckDisk(doc);
        if (doc.Conflict)
        {
            doc.Conflict = false;
            doc.DiskTime = File.Exists(doc.Full) ? File.GetLastWriteTimeUtc(doc.Full) : default;
            Log.Warn($"{doc.Rel} cambio en disco. Ctrl+S otra vez para sobrescribirlo, o cierra la pestana para descartar tu version");
            return false;
        }
        SceneManager.WriteAtomic(doc.Full, doc.Buffer.FileText);
        doc.Buffer.MarkSaved();
        doc.DiskTime = File.GetLastWriteTimeUtc(doc.Full);
        Log.Info($"Guardado: {doc.Rel}");
        if (_scripts != null && doc.Language == CodeLanguage.CSharp && doc.Full.StartsWith(_scripts.Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) _scripts.Recompile();
        return true;
    }

    public void SaveActive()
    {
        if (Active != null) Save(Active);
    }

    public void RequestClose(CodeDocument doc)
    {
        if (!doc.Buffer.Dirty)
        {
            Close(doc);
            return;
        }
        Gui.Open(new MenuPopup(Gui.Mouse.X, Gui.Mouse.Y + 8, 220, new[]
        {
            new MenuItem("Guardar y cerrar", () => { if (Save(doc)) Close(doc); }),
            new MenuItem("Cerrar sin guardar", () => Close(doc)),
            new MenuItem("Cancelar", () => { })
        }));
    }

    public void Close(CodeDocument doc)
    {
        int i = _docs.IndexOf(doc);
        if (i < 0) return;
        _docs.RemoveAt(i);
        if (Active == doc) Activate(null);
    }

    static void CheckDisk(CodeDocument doc)
    {
        if (!File.Exists(doc.Full)) return;
        var time = File.GetLastWriteTimeUtc(doc.Full);
        if (time == doc.DiskTime) return;
        if (!doc.Buffer.Dirty) Reload(doc);
        else doc.Conflict = true;
    }

    public void Update()
    {
        if (Raylib.GetTime() - _diskCheck > 1)
        {
            _diskCheck = Raylib.GetTime();
            foreach (var d in _docs)
            {
                if (d.Conflict) continue;
                try { CheckDisk(d); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        if (!Gui.CodeFocus || Gui.HasPopup || Active is not { } doc) return;
        int before = doc.Buffer.Version;
        var caret = doc.Buffer.Caret;
        Keys(doc.Buffer);
        if (doc.Buffer.Version != before || doc.Buffer.Caret != caret) _reveal = true;
    }

    int _pageLines = 20;

    void Keys(TextBuffer b)
    {
        bool shift = Gui.Shift, ctrl = Gui.Ctrl;
        for (int c = Raylib.GetCharPressed(); c > 0; c = Raylib.GetCharPressed())
            if (!ctrl && c >= 32 && c != 127 && c < 0x10000) b.Type((char)c);

        if (ctrl)
        {
            if (Gui.Pressed(KeyboardKey.Z))
            {
                if (shift) b.Redo();
                else b.Undo();
            }
            if (Gui.Pressed(KeyboardKey.Y)) b.Redo();
            if (Gui.Pressed(KeyboardKey.A)) b.SelectAll();
            if (Gui.Pressed(KeyboardKey.C) && b.HasSelection) Raylib.SetClipboardText(b.SelectedText);
            if (Gui.Pressed(KeyboardKey.X) && b.HasSelection)
            {
                Raylib.SetClipboardText(b.SelectedText);
                b.Insert("");
            }
            if (Gui.Pressed(KeyboardKey.V)) b.Insert(Raylib.GetClipboardText_() ?? "");
            if (Gui.Pressed(KeyboardKey.F)) _finding = _findFocus = true;
        }
        if (Gui.Pressed(KeyboardKey.F3) && _find.Length > 0) b.Find(_find);
        if (Gui.Pressed(KeyboardKey.Enter) || Gui.Pressed(KeyboardKey.KpEnter)) b.NewLine();
        if (Gui.Pressed(KeyboardKey.Tab)) b.Indent(shift);
        if (Gui.Pressed(KeyboardKey.Backspace)) b.Backspace(ctrl);
        if (Gui.Pressed(KeyboardKey.Delete)) b.DeleteForward(ctrl);

        var p = b.Caret;
        if (Gui.Pressed(KeyboardKey.Left)) b.MoveTo(b.HasSelection && !shift && !ctrl ? b.SelectionStart : ctrl ? b.WordLeft(p) : b.Left(p), shift);
        if (Gui.Pressed(KeyboardKey.Right)) b.MoveTo(b.HasSelection && !shift && !ctrl ? b.SelectionEnd : ctrl ? b.WordRight(p) : b.Right(p), shift);
        if (Gui.Pressed(KeyboardKey.Up)) Vertical(b, -1, shift);
        if (Gui.Pressed(KeyboardKey.Down)) Vertical(b, 1, shift);
        if (Gui.Pressed(KeyboardKey.PageUp)) Vertical(b, -_pageLines, shift);
        if (Gui.Pressed(KeyboardKey.PageDown)) Vertical(b, _pageLines, shift);
        if (Gui.Pressed(KeyboardKey.Home)) b.MoveTo(ctrl ? default : b.SmartHome(p), shift);
        if (Gui.Pressed(KeyboardKey.End)) b.MoveTo(new TextPos(ctrl ? int.MaxValue : p.Line, int.MaxValue), shift);
    }

    static void Vertical(TextBuffer b, int step, bool shift)
    {
        int visual = b.VisualColumn(b.Caret.Line, b.Caret.Col);
        int line = Math.Clamp(b.Caret.Line + step, 0, b.Lines.Count - 1);
        b.MoveTo(new TextPos(line, b.ColumnAt(line, visual)), shift);
    }

    public void DrawTabs(Rectangle r)
    {
        Raylib.DrawRectangleRec(r, Gui.Panel);
        Raylib.DrawLine((int)r.X, (int)(r.Y + r.Height - 1), (int)(r.X + r.Width), (int)(r.Y + r.Height - 1), Gui.Border);
        if (Gui.Button(new Rectangle(r.X, r.Y, 70, r.Height), "Escena", Active == null || Split)) Activate(null);
        float x = r.X + 72, end = r.X + r.Width - 76;
        float width = Math.Clamp((end - x) / MathF.Max(1, _docs.Count), 40, 170);
        for (int i = 0; i < _docs.Count; i++)
        {
            var d = _docs[i];
            var tab = new Rectangle(x, r.Y, width - 2, r.Height);
            if (tab.X + tab.Width > end + 1) break;
            if (d.Title.Length == 0 || d.TitleDirty != d.Buffer.Dirty)
            {
                d.TitleDirty = d.Buffer.Dirty;
                d.Title = Gui.Fit((d.TitleDirty ? "* " : "") + Path.GetFileName(d.Rel), 170 - 30, 14);
            }
            bool active = d == Active;
            Raylib.DrawRectangleRec(tab, active ? Gui.Selected : Gui.Hovered(tab) ? Gui.Hover : Gui.Header);
            Gui.Label(width < 160 ? Gui.Fit(d.Title, width - 28, 14) : d.Title, tab.X + 7, tab.Y + 6, d.Conflict ? Gui.Warn : Gui.Text, 14);
            var cross = new Rectangle(tab.X + tab.Width - 20, tab.Y + 5, 16, 16);
            Gui.Label("x", cross.X + 5, cross.Y, Gui.Hovered(cross) ? Gui.Error : Gui.Dim, 14);
            if (Gui.Clicked(cross) || (Gui.Hovered(tab) && Raylib.IsMouseButtonPressed(MouseButton.Middle)))
            {
                RequestClose(d);
                return;
            }
            if (Gui.Clicked(tab)) Activate(d);
            x += width;
        }
        if (Gui.Button(new Rectangle(r.X + r.Width - 74, r.Y, 74, r.Height), "Dividir", Split)) Split = !Split;
    }

    static Color ColorOf(TokenKind kind) => kind switch
    {
        TokenKind.Keyword => new Color(110, 160, 255, 255),
        TokenKind.Type => new Color(110, 210, 190, 255),
        TokenKind.String => new Color(225, 165, 120, 255),
        TokenKind.Number => new Color(185, 220, 150, 255),
        TokenKind.Comment => new Color(110, 150, 100, 255),
        TokenKind.Directive => new Color(190, 140, 220, 255),
        TokenKind.Key => new Color(150, 205, 250, 255),
        TokenKind.Symbol => new Color(180, 186, 198, 255),
        _ => Gui.Text
    };

    void Glyph(char c, float x, float y, Color color)
    {
        if (c <= ' ') return;
        Raylib.DrawTextCodepoint(_fontLoaded ? _font : Raylib.GetFontDefault(), c, new Vector2(x, y), GlyphSize, color);
    }

    void DrawNumber(int value, float right, float y, Color color)
    {
        do
        {
            right -= _cell;
            Glyph((char)('0' + value % 10), right, y, color);
            value /= 10;
        } while (value > 0);
    }

    static void EnsureStates(CodeDocument d)
    {
        var b = d.Buffer;
        if (d.StatesVersion == b.Version) return;
        d.StatesVersion = b.Version;
        if (d.States.Length < b.Lines.Count + 1) d.States = new int[b.Lines.Count + 256];
        int state = 0;
        d.Widest = 0;
        for (int i = 0; i < b.Lines.Count; i++)
        {
            d.States[i] = state;
            state = CodeHighlighter.Tokenize(b.Lines[i], d.Language, state, null);
            d.Widest = Math.Max(d.Widest, b.VisualColumn(i, b.Lines[i].Length));
        }
    }

    public void Draw(Rectangle r)
    {
        if (Active is not { } doc) return;
        EnsureStates(doc);
        var b = doc.Buffer;
        Raylib.DrawRectangleRec(r, Gui.Background);
        var status = new Rectangle(r.X, r.Y + r.Height - 22, r.Width, 22);
        float digits = MathF.Max(3, MathF.Floor(MathF.Log10(MathF.Max(1, b.Lines.Count))) + 1);
        float gutter = digits * _cell + 18;
        var text = new Rectangle(r.X + gutter, r.Y, r.Width - gutter, r.Height - status.Height);
        var body = new Rectangle(r.X, r.Y, r.Width, text.Height);
        _pageLines = Math.Max(1, (int)(text.Height / LineHeight) - 1);

        if (Gui.Hovered(body))
        {
            float wheel = Raylib.GetMouseWheelMove();
            if (Gui.Shift) doc.ScrollX -= wheel * _cell * 6;
            else doc.ScrollY -= wheel * LineHeight * 3;
        }
        if (_reveal)
        {
            _reveal = false;
            float cy = b.Caret.Line * LineHeight, cx = b.VisualColumn(b.Caret.Line, b.Caret.Col) * _cell;
            if (cy < doc.ScrollY) doc.ScrollY = MathF.Max(0, cy - LineHeight * 2);
            if (cy + LineHeight * 2 > doc.ScrollY + text.Height) doc.ScrollY = cy + LineHeight * 3 - text.Height;
            if (cx < doc.ScrollX) doc.ScrollX = MathF.Max(0, cx - _cell * 4);
            if (cx + _cell * 3 > doc.ScrollX + text.Width) doc.ScrollX = cx + _cell * 6 - text.Width;
        }
        doc.ScrollY = Math.Clamp(doc.ScrollY, 0, MathF.Max(0, (b.Lines.Count + 2) * LineHeight - text.Height));
        doc.ScrollX = Math.Clamp(doc.ScrollX, 0, MathF.Max(0, (doc.Widest + 8) * _cell - text.Width));

        var findBox = new Rectangle(r.X + r.Width - 268, r.Y + 6, 260, 26);
        Mouse(b, doc, text, body, _finding && Raylib.CheckCollisionPointRec(Gui.Mouse, findBox));

        int first = Math.Max(0, (int)(doc.ScrollY / LineHeight));
        int last = Math.Min(b.Lines.Count - 1, (int)((doc.ScrollY + text.Height) / LineHeight));
        var from = b.SelectionStart;
        var to = b.SelectionEnd;

        Raylib.DrawRectangleRec(new Rectangle(r.X, r.Y, gutter - 6, body.Height), Gui.Panel);
        Raylib.BeginScissorMode((int)body.X, (int)body.Y, (int)body.Width, (int)body.Height);
        for (int i = first; i <= last; i++)
        {
            float y = body.Y + i * LineHeight - doc.ScrollY;
            var issue = IssueAt(doc, i + 1);
            DrawNumber(i + 1, r.X + gutter - 12, y + 1, issue != null ? issue.Severity == "error" ? Gui.Error : Gui.Warn : i == b.Caret.Line ? Gui.Text : Gui.Dim);
        }
        Raylib.EndScissorMode();

        Raylib.BeginScissorMode((int)text.X, (int)text.Y, (int)text.Width, (int)text.Height);
        for (int i = first; i <= last; i++)
        {
            float y = text.Y + i * LineHeight - doc.ScrollY;
            string line = b.Lines[i];
            if (i == b.Caret.Line && Gui.CodeFocus) Raylib.DrawRectangleRec(new Rectangle(text.X, y, text.Width, LineHeight), new Color(28, 31, 38, 255));
            if (b.HasSelection && i >= from.Line && i <= to.Line)
            {
                float a = i == from.Line ? b.VisualColumn(i, from.Col) : 0;
                float z = i == to.Line ? b.VisualColumn(i, to.Col) : b.VisualColumn(i, line.Length) + 0.6f;
                Raylib.DrawRectangleRec(new Rectangle(text.X + 2 + a * _cell - doc.ScrollX, y, (z - a) * _cell, LineHeight), Gui.Selected);
            }
            _tokens.Clear();
            CodeHighlighter.Tokenize(line, doc.Language, doc.States[i], _tokens);
            foreach (var t in _tokens)
            {
                var color = ColorOf(t.Kind);
                int visual = b.VisualColumn(i, t.Start);
                for (int k = t.Start; k < t.Start + t.Length && k < line.Length; k++)
                {
                    float x = text.X + 2 + visual * _cell - doc.ScrollX;
                    if (x > text.X + text.Width) break;
                    if (x > text.X - _cell) Glyph(line[k], x, y + 1, color);
                    visual += line[k] == '\t' ? TextBuffer.TabSize - visual % TextBuffer.TabSize : 1;
                }
            }
            if (IssueAt(doc, i + 1) is { } bad)
            {
                float x = text.X + 2 + b.VisualColumn(i, bad.Column - 1) * _cell - doc.ScrollX;
                float w = MathF.Max(_cell * 2, (b.VisualColumn(i, line.Length) - b.VisualColumn(i, bad.Column - 1)) * _cell);
                Raylib.DrawRectangleRec(new Rectangle(x, y + LineHeight - 2, w, 2), bad.Severity == "error" ? Gui.Error : Gui.Warn);
            }
            if (i == b.Caret.Line && Gui.CodeFocus && Raylib.GetTime() % 1.0 < 0.6)
                Raylib.DrawRectangle((int)(text.X + 1 + b.VisualColumn(i, b.Caret.Col) * _cell - doc.ScrollX), (int)y, 2, LineHeight, Gui.Accent);
        }
        Raylib.EndScissorMode();

        float content = (b.Lines.Count + 2) * LineHeight;
        if (content > text.Height)
        {
            float bar = MathF.Max(24, text.Height * text.Height / content);
            float at = doc.ScrollY / (content - text.Height) * (text.Height - bar);
            Raylib.DrawRectangleRec(new Rectangle(r.X + r.Width - 5, text.Y + at, 4, bar), Gui.Border);
        }

        DrawStatus(doc, status);
        if (_finding) DrawFind(b, findBox);
        if (Gui.Enabled && Gui.CodeFocus && Raylib.IsMouseButtonPressed(MouseButton.Left) && !Gui.HasPopup && !Raylib.CheckCollisionPointRec(Gui.Mouse, r)) Gui.CodeFocus = false;
    }

    void Mouse(TextBuffer b, CodeDocument doc, Rectangle text, Rectangle body, bool blocked)
    {
        TextPos At()
        {
            int line = Math.Clamp((int)MathF.Floor((Gui.Mouse.Y - text.Y + doc.ScrollY) / LineHeight), 0, b.Lines.Count - 1);
            return new TextPos(line, b.ColumnAt(line, (Gui.Mouse.X - text.X - 2 + doc.ScrollX) / _cell));
        }

        if (!blocked && Gui.Clicked(body))
        {
            Gui.CommitFocus();
            Gui.CodeFocus = true;
            var p = At();
            if (Raylib.GetTime() - _lastClick < 0.35 && _lastClickAt == p) b.SelectWord(p);
            else
            {
                b.MoveTo(p, Gui.Shift);
                _selecting = true;
            }
            _lastClick = Raylib.GetTime();
            _lastClickAt = p;
            return;
        }
        if (!Raylib.IsMouseButtonDown(MouseButton.Left)) _selecting = false;
        if (!_selecting) return;
        var next = At();
        if (next == b.Caret) return;
        b.MoveTo(next, true);
        _reveal = true;
    }

    ScriptDiagnostic? IssueAt(CodeDocument doc, int line)
    {
        if (_scripts == null || doc.Language != CodeLanguage.CSharp) return null;
        foreach (var d in _scripts.Last.Diagnostics)
            if (d.Line == line && d.Path.Equals(doc.Full, StringComparison.OrdinalIgnoreCase)) return d;
        return null;
    }

    string _status = "";
    TextPos _statusCaret = new(-1, -1);
    int _statusVersion = -1;
    CodeDocument? _statusDoc;
    ScriptDiagnostic? _statusIssue;
    float _statusWidth;

    void DrawStatus(CodeDocument doc, Rectangle r)
    {
        var issue = IssueAt(doc, doc.Buffer.Caret.Line + 1);
        if (_statusDoc != doc || _statusCaret != doc.Buffer.Caret || _statusVersion != doc.Buffer.Version || _statusIssue != issue || _statusWidth != r.Width)
        {
            _statusWidth = r.Width;
            _statusDoc = doc;
            _statusCaret = doc.Buffer.Caret;
            _statusVersion = doc.Buffer.Version;
            _statusIssue = issue;
            _status = issue != null ? $"{issue.Code}: {issue.Message}" : $"{doc.Rel}   Lin {_statusCaret.Line + 1}, Col {_statusCaret.Col + 1}   Ctrl+S guardar | Ctrl+F buscar";
            _status = Gui.Fit(_status, r.Width - 16, 14);
        }
        Raylib.DrawRectangleRec(r, Gui.Header);
        if (doc.Conflict) Gui.Label("El archivo cambio en disco; tienes cambios sin guardar", r.X + 8, r.Y + 4, Gui.Warn, 14);
        else Gui.Label(_status, r.X + 8, r.Y + 4, issue == null ? Gui.Dim : issue.Severity == "error" ? Gui.Error : Gui.Warn, 14);
    }

    void DrawFind(TextBuffer b, Rectangle box)
    {
        Raylib.DrawRectangleRec(box, Gui.Panel);
        Raylib.DrawRectangleLinesEx(box, 1, Gui.Border);
        if (_findFocus)
        {
            _findFocus = false;
            Gui.Focus(_findSlot, 0, _find);
        }
        bool enter = Gui.IsFocused(_findSlot) && Raylib.IsKeyPressed(KeyboardKey.Enter);
        bool escape = Gui.IsFocused(_findSlot) && Raylib.IsKeyPressed(KeyboardKey.Escape);
        Gui.TextField(_findSlot, 0, new Rectangle(box.X + 3, box.Y + 3, 170, 20), _find, live: true, hint: "Buscar...");
        if (Gui.Button(new Rectangle(box.X + 176, box.Y + 3, 56, 20), "Sig. F3", size: 12) || enter)
        {
            if (b.Find(_find)) _reveal = true;
            if (enter) _findFocus = true;
        }
        if (Gui.Button(new Rectangle(box.X + 235, box.Y + 3, 21, 20), "x", size: 14) || escape)
        {
            _finding = false;
            Gui.CodeFocus = true;
        }
    }

    public void Shutdown()
    {
        if (_fontLoaded) Raylib.UnloadFont(_font);
        _fontLoaded = false;
    }
}
