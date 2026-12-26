namespace OneScript.Editor;

public enum TokenKind { Text, Keyword, Type, String, Number, Comment, Directive, Symbol, Key }

public readonly record struct Token(int Start, int Length, TokenKind Kind);

public enum CodeLanguage { Plain, CSharp, Glsl, Json }

public static class CodeHighlighter
{
    const int Normal = 0, Block = 1, Verbatim = 2, Raw = 3;

    static readonly HashSet<string> CSharp = new((
        "abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally " +
        "fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public " +
        "readonly record ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using " +
        "virtual void volatile while var async await when yield get set init and or not with global nint nuint required").Split(' '));

    static readonly HashSet<string> Glsl = new((
        "attribute break case const continue default discard do else false flat float for highp if in inout int invariant layout lowp mat2 mat3 mat4 mediump out precision " +
        "return sampler2D samplerCube smooth struct switch true uint uniform varying vec2 vec3 vec4 ivec2 ivec3 ivec4 bvec2 bvec3 bvec4 void while bool").Split(' '));

    public static CodeLanguage LanguageOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" => CodeLanguage.CSharp,
        ".json" => CodeLanguage.Json,
        ".glsl" or ".vert" or ".frag" or ".vs" or ".fs" => CodeLanguage.Glsl,
        _ => CodeLanguage.Plain
    };

    public static int Tokenize(string s, CodeLanguage language, int state, List<Token>? tokens)
    {
        void Add(int start, int end, TokenKind kind)
        {
            if (end > start) tokens?.Add(new Token(start, end - start, kind));
        }

        if (language == CodeLanguage.Plain)
        {
            Add(0, s.Length, TokenKind.Text);
            return Normal;
        }

        int i = 0;
        while (i < s.Length || state != Normal)
        {
            if (state == Block)
            {
                int end = s.IndexOf("*/", i, StringComparison.Ordinal);
                Add(i, end < 0 ? s.Length : end + 2, TokenKind.Comment);
                if (end < 0) return Block;
                i = end + 2;
                state = Normal;
                continue;
            }
            if (state == Raw)
            {
                int end = s.IndexOf("\"\"\"", i, StringComparison.Ordinal);
                Add(i, end < 0 ? s.Length : end + 3, TokenKind.String);
                if (end < 0) return Raw;
                i = end + 3;
                state = Normal;
                continue;
            }
            if (state == Verbatim)
            {
                int k = i;
                bool closed = false;
                while (k < s.Length)
                {
                    if (s[k++] != '"') continue;
                    if (k < s.Length && s[k] == '"')
                    {
                        k++;
                        continue;
                    }
                    closed = true;
                    break;
                }
                Add(i, k, TokenKind.String);
                if (!closed) return Verbatim;
                i = k;
                state = Normal;
                continue;
            }

            char c = s[i];
            int j = i;
            if (char.IsWhiteSpace(c))
            {
                while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
                i = j;
                continue;
            }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                Add(i, s.Length, TokenKind.Comment);
                return Normal;
            }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
            {
                int end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                Add(i, end < 0 ? s.Length : end + 2, TokenKind.Comment);
                if (end < 0) return Block;
                i = end + 2;
                continue;
            }
            if (c == '#' && language != CodeLanguage.Json && s.AsSpan(0, i).Trim().IsEmpty)
            {
                Add(i, s.Length, TokenKind.Directive);
                return Normal;
            }
            if (language == CodeLanguage.CSharp)
            {
                while (j < s.Length && s[j] is '$' or '@') j++;
                if (j < s.Length && s[j] == '"')
                {
                    if (string.CompareOrdinal(s, j, "\"\"\"", 0, 3) == 0)
                    {
                        Add(i, j + 3, TokenKind.String);
                        i = j + 3;
                        state = Raw;
                        continue;
                    }
                    if (s.AsSpan(i, j - i).Contains('@'))
                    {
                        Add(i, j + 1, TokenKind.String);
                        i = j + 1;
                        state = Verbatim;
                        continue;
                    }
                    i = Quoted(s, i, j, '"', language, Add);
                    continue;
                }
                j = i;
            }
            if (c == '"' || (c == '\'' && language == CodeLanguage.CSharp))
            {
                i = Quoted(s, i, i, c, language, Add);
                continue;
            }
            if (char.IsDigit(c) || (c == '-' && language == CodeLanguage.Json))
            {
                j++;
                while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_' || (s[j] == '.' && j + 1 < s.Length && char.IsDigit(s[j + 1])))) j++;
                Add(i, j, TokenKind.Number);
                i = j;
                continue;
            }
            if (char.IsLetter(c) || c == '_' || c == '@')
            {
                j++;
                while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
                Add(i, j, KindOf(s[i..j], language));
                i = j;
                continue;
            }
            Add(i, i + 1, TokenKind.Symbol);
            i++;
        }
        return Normal;
    }

    static TokenKind KindOf(string word, CodeLanguage language) => language switch
    {
        CodeLanguage.Json => word is "true" or "false" or "null" ? TokenKind.Keyword : TokenKind.Text,
        CodeLanguage.Glsl => Glsl.Contains(word) ? TokenKind.Keyword : TokenKind.Text,
        _ => CSharp.Contains(word) ? TokenKind.Keyword : char.IsUpper(word[0]) ? TokenKind.Type : TokenKind.Text
    };

    static int Quoted(string s, int start, int open, char quote, CodeLanguage language, Action<int, int, TokenKind> add)
    {
        int k = open + 1;
        while (k < s.Length && s[k] != quote) k += s[k] == '\\' ? 2 : 1;
        k = Math.Min(k + 1, s.Length);
        bool key = language == CodeLanguage.Json && s.AsSpan(k).TrimStart().StartsWith(":");
        add(start, k, key ? TokenKind.Key : TokenKind.String);
        return k;
    }
}
