using System.Globalization;
using System.Numerics;

namespace OneScript.Modeling;

public static class FormaSelect
{
    public const string FaceNames = "all, top, bottom, front, back, left, right, sides";
    public const string EdgeNames = "edges, top, bottom, front, back, left, right, sides, horizontal, convex, concave";

    static readonly Dictionary<string, Vector3> Directions = new()
    {
        ["top"] = Vector3.UnitY, ["bottom"] = -Vector3.UnitY, ["front"] = Vector3.UnitZ,
        ["back"] = -Vector3.UnitZ, ["right"] = Vector3.UnitX, ["left"] = -Vector3.UnitX
    };

    static Exception Unknown(string word, string names) =>
        new ArgumentException($"Selector desconocido '{word}' (usa {names}; combina con '+', filtra con '&', p. ej. \"top & y>0.5\")");

    static bool? Filter(string word, Vector3 p)
    {
        int at = word.IndexOfAny(new[] { '<', '>' });
        if (at < 0) return null;
        string axis = word[..at].Trim().ToLowerInvariant();
        if (axis is not ("x" or "y" or "z") || !float.TryParse(word[(at + 1)..].TrimStart('=').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float limit))
            throw new ArgumentException($"Filtro invalido '{word}' (usa x, y o z con < o >, p. ej. y>0.5)");
        float v = axis == "x" ? p.X : axis == "y" ? p.Y : p.Z;
        return word[at] == '>' ? v > limit : v < limit;
    }

    static bool IsSide(Vector3 n) => MathF.Abs(n.Y) < 0.7f;

    static bool Facing(string word, Vector3 n, string names) => word switch
    {
        "all" => true,
        "sides" => IsSide(n),
        _ => Directions.TryGetValue(word, out var d) ? Vector3.Dot(n, d) > 0.7f : throw Unknown(word, names)
    };

    public static HashSet<int> Faces(FormaMesh m, string select)
    {
        var result = new HashSet<int>();
        foreach (var group in select.Split('+'))
        {
            var words = group.Split('&', StringSplitOptions.TrimEntries);
            for (int f = 0; f < m.F.Count; f++)
            {
                var n = m.Normal(m.F[f]);
                var c = m.Center(m.F[f]);
                bool ok = true;
                foreach (var w in words) ok = (Filter(w, c) ?? Facing(w.ToLowerInvariant(), n, FaceNames)) && ok;
                if (ok) result.Add(f);
            }
        }
        if (result.Count == 0) throw new ArgumentException($"El selector '{select}' no encontro caras");
        return result;
    }

    public static HashSet<(int, int)> Edges(FormaMesh m, string select, float angle = FormaMesh.SharpAngle)
    {
        var directed = m.Directed();
        var normals = m.Normals();
        float cos = MathF.Cos(angle * OneScript.Core.MathUtil.Deg2Rad);
        var sharp = new List<(int A, int B, Vector3 N, Vector3 O, bool Convex)>();
        foreach (var ((a, b), f) in directed)
        {
            if (a > b || !directed.TryGetValue((b, a), out int g)) continue;
            Vector3 n = normals[f], o = normals[g];
            if (Vector3.Dot(n, o) > cos) continue;
            sharp.Add((a, b, n, o, Vector3.Dot(Vector3.Cross(n, o), m.V[b] - m.V[a]) > 0));
        }
        var result = new HashSet<(int, int)>();
        foreach (var group in select.Split('+'))
        {
            var words = group.Split('&', StringSplitOptions.TrimEntries);
            foreach (var e in sharp)
            {
                var dir = Vector3.Normalize(m.V[e.B] - m.V[e.A]);
                bool ok = true;
                foreach (var raw in words)
                {
                    string w = raw.ToLowerInvariant();
                    ok = (Filter(w, (m.V[e.A] + m.V[e.B]) * 0.5f) ?? w switch
                    {
                        "edges" or "all" => true,
                        "convex" => e.Convex,
                        "concave" => !e.Convex,
                        "sides" or "vertical" => MathF.Abs(dir.Y) > 0.7f,
                        "horizontal" => MathF.Abs(dir.Y) < 0.3f,
                        _ => Facing(w, e.N, EdgeNames) || Facing(w, e.O, EdgeNames)
                    }) && ok;
                }
                if (ok) result.Add((e.A, e.B));
            }
        }
        if (result.Count == 0) throw new ArgumentException($"El selector '{select}' no encontro aristas de mas de {angle:0} grados");
        return result;
    }
}
