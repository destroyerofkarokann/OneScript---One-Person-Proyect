using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Raylib_cs;

namespace OneScript.Core;

public static class JsonUtil
{
    public static readonly JsonWriterOptions Indented = new() { Indented = true };

    public static bool Has(this JsonElement e, string key, out JsonElement value)
    {
        value = default;
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out value) && value.ValueKind != JsonValueKind.Null;
    }

    public static bool Has(this JsonElement e, string key) => e.Has(key, out _);

    public static string Str(this JsonElement e, string key, string def = "")
    {
        if (!e.Has(key, out var v)) return def;
        return v.ValueKind == JsonValueKind.String ? v.GetString()! : throw Bad(key, "texto");
    }

    public static float Num(this JsonElement e, string key, float def = 0)
    {
        if (!e.Has(key, out var v)) return def;
        return v.ValueKind == JsonValueKind.Number ? v.GetSingle() : throw Bad(key, "numero");
    }

    public static int Int(this JsonElement e, string key, int def = 0)
    {
        if (!e.Has(key, out var v)) return def;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : throw Bad(key, "entero");
    }

    public static bool Flag(this JsonElement e, string key, bool def = false)
    {
        if (!e.Has(key, out var v)) return def;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Bad(key, "true/false")
        };
    }

    public static Vector3 ToVec3(this JsonElement a, string key)
    {
        if (a.ValueKind == JsonValueKind.Array && a.GetArrayLength() == 3)
            return new Vector3(F(a[0], key), F(a[1], key), F(a[2], key));
        if (a.ValueKind == JsonValueKind.Object)
            return new Vector3(a.Num("x"), a.Num("y"), a.Num("z"));
        throw Bad(key, "[x, y, z]");
    }

    public static Vector2 ToVec2(this JsonElement a, string key)
    {
        if (a.ValueKind == JsonValueKind.Array && a.GetArrayLength() == 2)
            return new Vector2(F(a[0], key), F(a[1], key));
        if (a.ValueKind == JsonValueKind.Object)
            return new Vector2(a.Num("x"), a.Num("y"));
        throw Bad(key, "[x, y]");
    }

    public static Vector3 Vec3(this JsonElement e, string key, Vector3 def) => e.Has(key, out var v) ? v.ToVec3(key) : def;

    public static Vector2 Vec2(this JsonElement e, string key, Vector2 def) => e.Has(key, out var v) ? v.ToVec2(key) : def;

    public static Vector3 Scale3(this JsonElement e, string key, Vector3 def)
    {
        if (!e.Has(key, out var v)) return def;
        return v.ValueKind == JsonValueKind.Number ? new Vector3(v.GetSingle()) : v.ToVec3(key);
    }

    public static Quaternion Rot(this JsonElement e, string key, Quaternion def)
    {
        if (!e.Has(key, out var v)) return def;
        if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 4)
        {
            var q = new Quaternion(F(v[0], key), F(v[1], key), F(v[2], key), F(v[3], key));
            return MathF.Abs(q.LengthSquared() - 1f) < 1e-5f ? q : Quaternion.Normalize(q);
        }
        return MathUtil.FromEuler(v.ToVec3(key));
    }

    public static Rectangle Rect(this JsonElement e, string key, Rectangle def)
    {
        if (!e.Has(key, out var v)) return def;
        if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 4)
            return new Rectangle(F(v[0], key), F(v[1], key), F(v[2], key), F(v[3], key));
        throw Bad(key, "[x, y, ancho, alto]");
    }

    public static Color Col(this JsonElement e, string key, Color def)
    {
        if (!e.Has(key, out var v)) return def;
        if (v.ValueKind == JsonValueKind.String) return ParseColor(v.GetString()!, key);
        if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() is 3 or 4)
        {
            byte C(int i) => (byte)Math.Clamp(v[i].GetInt32(), 0, 255);
            return new Color(C(0), C(1), C(2), v.GetArrayLength() == 4 ? C(3) : (byte)255);
        }
        throw Bad(key, "color hex \"#RRGGBB\" o [r, g, b, a]");
    }

    public static Color ParseColor(string text, string key = "color")
    {
        string s = text.Trim().TrimStart('#');
        if (s.Length is not (6 or 8) || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint c))
            throw Bad(key, "color hex \"#RRGGBB\" o \"#RRGGBBAA\"");
        if (s.Length == 6) c = (c << 8) | 0xFF;
        return new Color((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
    }

    public static string ToHex(Color c) =>
        c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.R:X2}{c.G:X2}{c.B:X2}{c.A:X2}";

    public static void WriteVec3(this Utf8JsonWriter w, string name, Vector3 v)
    {
        w.WriteStartArray(name);
        w.WriteNumberValue(v.X);
        w.WriteNumberValue(v.Y);
        w.WriteNumberValue(v.Z);
        w.WriteEndArray();
    }

    public static void WriteVec2(this Utf8JsonWriter w, string name, Vector2 v)
    {
        w.WriteStartArray(name);
        w.WriteNumberValue(v.X);
        w.WriteNumberValue(v.Y);
        w.WriteEndArray();
    }

    public static void WriteQuat(this Utf8JsonWriter w, string name, Quaternion q)
    {
        w.WriteStartArray(name);
        w.WriteNumberValue(q.X);
        w.WriteNumberValue(q.Y);
        w.WriteNumberValue(q.Z);
        w.WriteNumberValue(q.W);
        w.WriteEndArray();
    }

    public static void WriteColor(this Utf8JsonWriter w, string name, Color c) => w.WriteString(name, ToHex(c));

    public static float[] Arr(Vector3 v) => new[] { v.X, v.Y, v.Z };

    public static float[] Arr(Vector2 v) => new[] { v.X, v.Y };

    public static string Write(Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, Indented)) body(w);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    static float F(JsonElement v, string key) =>
        v.ValueKind == JsonValueKind.Number ? v.GetSingle() : throw Bad(key, "numerico");

    public static ArgumentException Bad(string key, string expected) => new($"'{key}' debe ser {expected}");
}
