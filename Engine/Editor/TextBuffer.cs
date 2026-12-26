using System.Text;

namespace OneScript.Editor;

public readonly record struct TextPos(int Line, int Col) : IComparable<TextPos>
{
    public int CompareTo(TextPos o) => Line != o.Line ? Line.CompareTo(o.Line) : Col.CompareTo(o.Col);
    public static bool operator <(TextPos a, TextPos b) => a.CompareTo(b) < 0;
    public static bool operator >(TextPos a, TextPos b) => a.CompareTo(b) > 0;
}

public sealed class TextBuffer
{
    sealed class Edit
    {
        public TextPos Start, Caret, Anchor;
        public string Removed = "", Inserted = "";
        public bool Typing;
    }

    public const int TabSize = 4;
    const int UndoLimit = 2000;

    readonly List<string> _lines = new() { "" };
    readonly List<Edit> _undo = new();
    readonly List<Edit> _redo = new();
    int _savedAt;
    string _newLine = "\n";
    bool _bom;

    public IReadOnlyList<string> Lines => _lines;
    public TextPos Caret { get; private set; }
    public TextPos Anchor { get; private set; }
    public int Version { get; private set; }
    public bool Dirty => _undo.Count != _savedAt;
    public bool HasSelection => Caret != Anchor;
    public TextPos SelectionStart => Caret < Anchor ? Caret : Anchor;
    public TextPos SelectionEnd => Caret > Anchor ? Caret : Anchor;

    public void Load(string text)
    {
        _bom = text.StartsWith('\uFEFF');
        if (_bom) text = text[1..];
        int crlf = 0, lf = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n') continue;
            if (i > 0 && text[i - 1] == '\r') crlf++;
            else lf++;
        }
        _newLine = crlf > lf ? "\r\n" : "\n";
        _lines.Clear();
        _lines.AddRange(Normalize(text).Split('\n'));
        _undo.Clear();
        _redo.Clear();
        _savedAt = 0;
        Version++;
        MoveTo(Caret);
    }

    public string FileText => (_bom ? "\uFEFF" : "") + string.Join(_newLine, _lines);

    public string SelectedText => Range(SelectionStart, SelectionEnd);

    public void MarkSaved()
    {
        _savedAt = _undo.Count;
        if (_undo.Count > 0) _undo[^1].Typing = false;
    }

    static string Normalize(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    TextPos Clamp(TextPos p)
    {
        int line = Math.Clamp(p.Line, 0, _lines.Count - 1);
        return new TextPos(line, Math.Clamp(p.Col, 0, _lines[line].Length));
    }

    public void MoveTo(TextPos p, bool select = false)
    {
        Caret = Clamp(p);
        if (!select) Anchor = Caret;
        else Anchor = Clamp(Anchor);
        if (_undo.Count > 0) _undo[^1].Typing = false;
    }

    public void Select(TextPos from, TextPos to)
    {
        MoveTo(from);
        MoveTo(to, true);
    }

    public void SelectAll() => Select(default, new TextPos(_lines.Count - 1, int.MaxValue));

    string Range(TextPos a, TextPos b)
    {
        if (a.Line == b.Line) return _lines[a.Line][a.Col..b.Col];
        var sb = new StringBuilder(_lines[a.Line][a.Col..]);
        for (int i = a.Line + 1; i < b.Line; i++) sb.Append('\n').Append(_lines[i]);
        return sb.Append('\n').Append(_lines[b.Line][..b.Col]).ToString();
    }

    static TextPos After(TextPos start, string text)
    {
        int breaks = 0, last = -1;
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\n')
            {
                breaks++;
                last = i;
            }
        return breaks == 0 ? new TextPos(start.Line, start.Col + text.Length) : new TextPos(start.Line + breaks, text.Length - last - 1);
    }

    void Apply(TextPos start, string removed, string inserted)
    {
        var end = After(start, removed);
        string head = _lines[start.Line][..start.Col], tail = _lines[end.Line][end.Col..];
        var parts = inserted.Split('\n');
        parts[0] = head + parts[0];
        parts[^1] += tail;
        if (parts.Length == 1 && start.Line == end.Line) _lines[start.Line] = parts[0];
        else
        {
            _lines.RemoveRange(start.Line, end.Line - start.Line + 1);
            _lines.InsertRange(start.Line, parts);
        }
        Version++;
    }

    public void Replace(TextPos a, TextPos b, string text, bool typing = false)
    {
        a = Clamp(a);
        b = Clamp(b);
        if (b < a) (a, b) = (b, a);
        text = Normalize(text);
        string removed = Range(a, b);
        if (removed.Length == 0 && text.Length == 0) return;
        var caret = Caret;
        var anchor = Anchor;
        Apply(a, removed, text);
        Caret = Anchor = After(a, text);

        if (_savedAt > _undo.Count) _savedAt = -1;
        _redo.Clear();
        if (typing && removed.Length == 0 && _undo.Count > 0 && _undo.Count != _savedAt && _undo[^1] is { Typing: true } last && After(last.Start, last.Inserted) == a)
        {
            last.Inserted += text;
            return;
        }
        _undo.Add(new Edit { Start = a, Removed = removed, Inserted = text, Caret = caret, Anchor = anchor, Typing = typing && removed.Length == 0 });
        if (_undo.Count <= UndoLimit) return;
        _undo.RemoveAt(0);
        _savedAt = _savedAt <= 0 ? -1 : _savedAt - 1;
    }

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var e = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Apply(e.Start, e.Inserted, e.Removed);
        _redo.Add(e);
        Caret = e.Caret;
        Anchor = e.Anchor;
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var e = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        Apply(e.Start, e.Removed, e.Inserted);
        e.Typing = false;
        _undo.Add(e);
        Caret = Anchor = After(e.Start, e.Inserted);
        return true;
    }

    public void Insert(string text) => Replace(SelectionStart, SelectionEnd, text);

    public void Type(char c)
    {
        string line = _lines[Caret.Line];
        if (c == '}' && !HasSelection && Caret.Col >= TabSize && line[..Caret.Col].All(ch => ch == ' '))
        {
            Replace(new TextPos(Caret.Line, Caret.Col - TabSize), Caret, "}");
            return;
        }
        Replace(SelectionStart, SelectionEnd, c.ToString(), true);
    }

    public void NewLine()
    {
        var at = SelectionStart;
        string line = _lines[at.Line][..at.Col];
        string indent = line[..(line.Length - line.TrimStart().Length)];
        if (line.TrimEnd().EndsWith('{')) indent += new string(' ', TabSize);
        Insert("\n" + indent);
    }

    public void Backspace(bool word = false)
    {
        if (HasSelection) Insert("");
        else Replace(word ? WordLeft(Caret) : BackFrom(Caret), Caret, "");
    }

    TextPos BackFrom(TextPos p)
    {
        if (p.Col >= TabSize && p.Col % TabSize == 0 && _lines[p.Line].AsSpan(0, p.Col).Trim(' ').IsEmpty) return new TextPos(p.Line, p.Col - TabSize);
        return Left(p);
    }

    public void DeleteForward(bool word = false)
    {
        if (HasSelection) Insert("");
        else Replace(Caret, word ? WordRight(Caret) : Right(Caret), "");
    }

    public void Indent(bool back)
    {
        var a = SelectionStart;
        var b = SelectionEnd;
        if (!back && a.Line == b.Line)
        {
            Insert(new string(' ', TabSize - a.Col % TabSize));
            return;
        }
        int last = b.Line > a.Line && b.Col == 0 ? b.Line - 1 : b.Line;
        var text = new StringBuilder();
        for (int i = a.Line; i <= last; i++)
        {
            string line = _lines[i];
            if (back)
            {
                int n = 0;
                if (line.StartsWith('\t')) n = 1;
                else while (n < TabSize && n < line.Length && line[n] == ' ') n++;
                line = line[n..];
            }
            else if (line.Length > 0) line = new string(' ', TabSize) + line;
            text.Append(i > a.Line ? "\n" : "").Append(line);
        }
        var start = new TextPos(a.Line, 0);
        var end = new TextPos(last, _lines[last].Length);
        string next = text.ToString();
        if (next == Range(start, end)) return;
        Replace(start, end, next);
        Select(start, new TextPos(last, int.MaxValue));
    }

    public TextPos Left(TextPos p) => p.Col > 0 ? p with { Col = p.Col - 1 } : p.Line > 0 ? new TextPos(p.Line - 1, _lines[p.Line - 1].Length) : p;

    public TextPos Right(TextPos p) => p.Col < _lines[p.Line].Length ? p with { Col = p.Col + 1 } : p.Line < _lines.Count - 1 ? new TextPos(p.Line + 1, 0) : p;

    static bool Word(char c) => char.IsLetterOrDigit(c) || c == '_';

    public TextPos WordLeft(TextPos p)
    {
        if (p.Col == 0) return Left(p);
        string s = _lines[p.Line];
        int i = p.Col;
        while (i > 0 && char.IsWhiteSpace(s[i - 1])) i--;
        if (i > 0 && Word(s[i - 1])) while (i > 0 && Word(s[i - 1])) i--;
        else if (i > 0) i--;
        return new TextPos(p.Line, i);
    }

    public TextPos WordRight(TextPos p)
    {
        string s = _lines[p.Line];
        if (p.Col >= s.Length) return Right(p);
        int i = p.Col;
        if (Word(s[i])) while (i < s.Length && Word(s[i])) i++;
        else if (!char.IsWhiteSpace(s[i])) i++;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        return new TextPos(p.Line, i);
    }

    public void SelectWord(TextPos p)
    {
        p = Clamp(p);
        string s = _lines[p.Line];
        int a = p.Col, b = p.Col;
        while (a > 0 && Word(s[a - 1])) a--;
        while (b < s.Length && Word(s[b])) b++;
        Select(new TextPos(p.Line, a), new TextPos(p.Line, b));
    }

    public TextPos SmartHome(TextPos p)
    {
        string s = _lines[p.Line];
        int text = s.Length - s.TrimStart().Length;
        return new TextPos(p.Line, p.Col == text ? 0 : text);
    }

    public bool Find(string text, bool fromCaret = true)
    {
        if (text.Length == 0) return false;
        var start = fromCaret ? SelectionEnd : SelectionStart;
        for (int n = 0; n <= _lines.Count; n++)
        {
            int line = (start.Line + n) % _lines.Count;
            int col = n == 0 ? start.Col : 0;
            int at = _lines[line].IndexOf(text, Math.Min(col, _lines[line].Length), StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            Select(new TextPos(line, at), new TextPos(line, at + text.Length));
            return true;
        }
        return false;
    }

    public int VisualColumn(int line, int col)
    {
        string s = _lines[line];
        int v = 0;
        for (int i = 0; i < col && i < s.Length; i++) v += s[i] == '\t' ? TabSize - v % TabSize : 1;
        return v;
    }

    public int ColumnAt(int line, float visual)
    {
        string s = _lines[line];
        int v = 0;
        for (int i = 0; i < s.Length; i++)
        {
            int w = s[i] == '\t' ? TabSize - v % TabSize : 1;
            if (visual < v + w * 0.5f) return i;
            v += w;
        }
        return s.Length;
    }
}
