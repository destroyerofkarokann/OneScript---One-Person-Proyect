using System.Globalization;
using System.Text;

namespace OneScript.Procedural;

sealed class SpecText
{
    readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    readonly string _source;

    public string Head { get; }

    public SpecText(string text, string prefix)
    {
        _source = text;
        var parts = text.Trim()[prefix.Length..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) throw new ArgumentException($"Referencia procedural vacia: '{text}'");
        Head = parts[0].ToLowerInvariant();
        for (int i = 1; i < parts.Length; i++)
        {
            int eq = parts[i].IndexOf('=');
            if (eq <= 0) throw new ArgumentException($"'{parts[i]}' no es clave=valor en '{text}'");
            _values[parts[i][..eq]] = parts[i][(eq + 1)..];
        }
    }

    public string? Text(string key) => _values.GetValueOrDefault(key);

    public float Num(string key, float def)
    {
        if (!_values.TryGetValue(key, out var v)) return def;
        return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f) ? f : throw new ArgumentException($"'{key}' debe ser numero en '{_source}'");
    }

    public int Int(string key, int def)
    {
        if (!_values.TryGetValue(key, out var v)) return def;
        return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) ? i : throw new ArgumentException($"'{key}' debe ser entero en '{_source}'");
    }

    public static void Append(StringBuilder sb, string key, float value, float def)
    {
        if (value != def) sb.Append(';').Append(key).Append('=').Append(value.ToString("R", CultureInfo.InvariantCulture));
    }

    public static void Append(StringBuilder sb, string key, string? value)
    {
        if (!string.IsNullOrEmpty(value)) sb.Append(';').Append(key).Append('=').Append(value);
    }
}
