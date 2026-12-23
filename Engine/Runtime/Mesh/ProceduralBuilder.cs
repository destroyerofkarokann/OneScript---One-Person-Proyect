using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Meshes;

public static class ProceduralBuilder
{
    public const int MaxTriangles = 150_000;
    public const int MaxParts = 256;
    public static readonly string[] PartTypes = { "box", "sphere", "cylinder", "cone", "prism", "capsule", "torus", "extrude" };

    public static MeshData Build(JsonElement recipe)
    {
        if (!recipe.Has("parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("La receta necesita 'parts': [ {type, ...}, ... ]");
        int count = parts.GetArrayLength();
        if (count is 0 or > MaxParts) throw new ArgumentException($"'parts' debe tener entre 1 y {MaxParts} elementos");

        var data = new MeshData();
        int index = 0;
        foreach (var part in parts.EnumerateArray())
        {
            try { BuildPart(part, data); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                throw new ArgumentException($"parts[{index}] ({part.Str("type", "?")}): {ex.Message}", ex);
            }
            index++;
        }
        if (data.TriangleCount == 0) throw new ArgumentException("La malla resultante esta vacia");
        return data;
    }

    static void BuildPart(JsonElement p, MeshData data)
    {
        string type = p.Str("type").ToLowerInvariant();
        var color = p.Col("color", new Color(200, 200, 200, 255));
        var xf = MathUtil.Trs(p.Vec3("position", Vector3.Zero), p.Rot("rotation", Quaternion.Identity), p.Scale3("scale", Vector3.One));
        var part = new Part(Math.Clamp(p.Int("segments", type is "sphere" or "capsule" or "torus" ? 20 : 16), 3, 64));
        bool smooth;

        switch (type)
        {
            case "box":
            {
                var size = p.Scale3("size", Vector3.One);
                var h = Vector3.Abs(size) * 0.5f;
                float min = MathF.Min(h.X, MathF.Min(h.Y, h.Z));
                part.Box(h, Bevel(p, min * 0.12f, min * 0.9f));
                smooth = p.Flag("smooth", false);
                break;
            }
            case "sphere":
            {
                float r = Positive(p.Num("radius", 0.5f), "radius");
                int rings = Math.Max(4, part.Segments / 2);
                part.Lathe(Enumerable.Range(0, rings + 1).Select(i =>
                {
                    float a = MathF.PI * i / rings - MathF.PI / 2;
                    return new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r);
                }).ToArray());
                smooth = p.Flag("smooth", true);
                break;
            }
            case "cylinder":
            {
                float r = Positive(p.Num("radius", 0.5f), "radius");
                float h = Positive(p.Num("height", 1f), "height");
                part.Frustum(r, p.Num("radiusTop", r), h, Bevel(p, MathF.Min(r, h * 0.5f) * 0.12f, MathF.Min(r, h * 0.5f) * 0.9f));
                smooth = p.Flag("smooth", true);
                break;
            }
            case "cone":
            {
                float r = Positive(p.Num("radius", 0.5f), "radius");
                float h = Positive(p.Num("height", 1f), "height");
                part.Frustum(r, MathF.Max(0, p.Num("radiusTop", 0f)), h, Bevel(p, MathF.Min(r, h * 0.5f) * 0.08f, MathF.Min(r, h * 0.5f) * 0.9f));
                smooth = p.Flag("smooth", true);
                break;
            }
            case "prism":
            {
                int sides = Math.Clamp(p.Int("sides", 6), 3, 32);
                float r = Positive(p.Num("radius", 0.5f), "radius");
                float h = Positive(p.Num("height", 1f), "height");
                part.Segments = sides;
                part.Frustum(r, p.Num("radiusTop", r), h, Bevel(p, MathF.Min(r, h * 0.5f) * 0.1f, MathF.Min(r, h * 0.5f) * 0.9f));
                smooth = p.Flag("smooth", false);
                break;
            }
            case "capsule":
            {
                float r = Positive(p.Num("radius", 0.3f), "radius");
                float h = MathF.Max(p.Num("height", 1.2f), r * 2);
                float half = h * 0.5f - r;
                int q = Math.Max(3, part.Segments / 4);
                var profile = new List<Vector2>();
                for (int i = 0; i <= q; i++)
                {
                    float a = -MathF.PI / 2 + MathF.PI / 2 * i / q;
                    profile.Add(new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r - half));
                }
                for (int i = 0; i <= q; i++)
                {
                    float a = MathF.PI / 2 * i / q;
                    profile.Add(new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r + half));
                }
                part.Lathe(profile.ToArray());
                smooth = p.Flag("smooth", true);
                break;
            }
            case "torus":
            {
                float major = Positive(p.Num("radius", 0.5f), "radius");
                float minor = Positive(p.Num("tube", 0.15f), "tube");
                part.Torus(major, minor, Math.Clamp(p.Int("sides", 12), 3, 48));
                smooth = p.Flag("smooth", true);
                break;
            }
            case "extrude":
            {
                if (!p.Has("path", out var pathEl) || pathEl.ValueKind != JsonValueKind.Array || pathEl.GetArrayLength() is < 2 or > 64)
                    throw new ArgumentException("'path' necesita de 2 a 64 puntos [x,y,z]");
                var ctrl = pathEl.EnumerateArray().Select(e => e.ToVec3("path")).ToArray();
                float r0 = Positive(p.Num("radius", 0.1f), "radius");
                part.Extrude(ctrl, r0, MathF.Max(0, p.Num("radiusEnd", r0)));
                smooth = p.Flag("smooth", true);
                break;
            }
            default:
                throw new ArgumentException($"type desconocido '{type}' (usa {string.Join(", ", PartTypes)})");
        }

        part.Emit(data, xf, color, smooth, Math.Clamp(p.Num("smoothAngle", 50f), 0f, 180f));
        if (data.TriangleCount > MaxTriangles) throw new InvalidOperationException($"Se supero el limite de {MaxTriangles} triangulos");
    }

    static float Bevel(JsonElement p, float auto, float max)
    {
        float b = p.Has("bevel") ? p.Num("bevel") : auto;
        return Math.Clamp(b, 0f, MathF.Max(max, 0f));
    }

    static float Positive(float v, string key) => v > 0 ? v : throw JsonUtil.Bad(key, "mayor que 0");

    sealed class Part
    {
        readonly List<Vector3> _pos = new();

        public Part(int segments) => Segments = segments;

        public int Segments;

        void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 inside)
        {
            var n = Vector3.Cross(b - a, c - a);
            if (n.LengthSquared() < 1e-12f) return;
            if (Vector3.Dot(n, (a + b + c) / 3f - inside) < 0) (b, c) = (c, b);
            _pos.Add(a);
            _pos.Add(b);
            _pos.Add(c);
            if (_pos.Count / 3 > MaxTriangles) throw new InvalidOperationException($"Se supero el limite de {MaxTriangles} triangulos");
        }

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 inside)
        {
            Tri(a, b, c, inside);
            Tri(a, c, d, inside);
        }

        public void Lathe(Vector2[] profile)
        {
            int seg = Segments;
            for (int s = 0; s < seg; s++)
            {
                float a0 = MathF.Tau * s / seg, a1 = MathF.Tau * (s + 1) / seg;
                for (int i = 0; i + 1 < profile.Length; i++)
                {
                    var inside = new Vector3(0, (profile[i].Y + profile[i + 1].Y) * 0.5f, 0);
                    Quad(At(profile[i], a0), At(profile[i + 1], a0), At(profile[i + 1], a1), At(profile[i], a1), inside);
                }
            }
        }

        static Vector3 At(Vector2 q, float a) => new(q.X * MathF.Cos(a), q.Y, q.X * MathF.Sin(a));

        public void Frustum(float rBottom, float rTop, float height, float bevel)
        {
            float h = height * 0.5f;
            float bb = MathF.Min(bevel, rBottom * 0.9f);
            float bt = MathF.Min(bevel, rTop * 0.9f);
            var profile = new List<Vector2> { new(0, -h) };
            if (bb > 0) { profile.Add(new(rBottom - bb, -h)); profile.Add(new(rBottom, -h + bb)); }
            else profile.Add(new(rBottom, -h));
            if (rTop > 0)
            {
                if (bt > 0) { profile.Add(new(rTop, h - bt)); profile.Add(new(rTop - bt, h)); }
                else profile.Add(new(rTop, h));
            }
            profile.Add(new(0, h));
            Lathe(profile.ToArray());
        }

        public void Box(Vector3 h, float b)
        {
            Vector3 K(int axis, float x, float y, float z)
            {
                var v = new Vector3(x * (h.X - b), y * (h.Y - b), z * (h.Z - b));
                v[axis] = axis == 0 ? x * h.X : axis == 1 ? y * h.Y : z * h.Z;
                return v;
            }
            float[] S = { -1, 1 };
            foreach (var s in S)
            {
                Quad(K(0, s, -1, -1), K(0, s, 1, -1), K(0, s, 1, 1), K(0, s, -1, 1), Vector3.Zero);
                Quad(K(1, -1, s, -1), K(1, 1, s, -1), K(1, 1, s, 1), K(1, -1, s, 1), Vector3.Zero);
                Quad(K(2, -1, -1, s), K(2, 1, -1, s), K(2, 1, 1, s), K(2, -1, 1, s), Vector3.Zero);
            }
            if (b <= 0) return;
            foreach (var i in S)
                foreach (var j in S)
                {
                    Quad(K(0, i, j, -1), K(0, i, j, 1), K(1, i, j, 1), K(1, i, j, -1), Vector3.Zero);
                    Quad(K(0, i, -1, j), K(0, i, 1, j), K(2, i, 1, j), K(2, i, -1, j), Vector3.Zero);
                    Quad(K(1, -1, i, j), K(1, 1, i, j), K(2, 1, i, j), K(2, -1, i, j), Vector3.Zero);
                    foreach (var k in S) Tri(K(0, i, j, k), K(1, i, j, k), K(2, i, j, k), Vector3.Zero);
                }
        }

        public void Torus(float major, float minor, int sides)
        {
            int seg = Segments;
            Vector3 P(int s, int t)
            {
                float u = MathF.Tau * s / seg, v = MathF.Tau * t / sides;
                float r = major + minor * MathF.Cos(v);
                return new Vector3(r * MathF.Cos(u), minor * MathF.Sin(v), r * MathF.Sin(u));
            }
            for (int s = 0; s < seg; s++)
            {
                float um = MathF.Tau * (s + 0.5f) / seg;
                var center = new Vector3(major * MathF.Cos(um), 0, major * MathF.Sin(um));
                for (int t = 0; t < sides; t++)
                    Quad(P(s, t), P(s + 1, t), P(s + 1, t + 1), P(s, t + 1), center);
            }
        }

        public void Extrude(Vector3[] ctrl, float r0, float r1)
        {
            var pts = new List<Vector3> { ctrl[0] };
            for (int i = 0; i + 1 < ctrl.Length; i++)
            {
                Vector3 p0 = ctrl[Math.Max(i - 1, 0)], p1 = ctrl[i], p2 = ctrl[i + 1], p3 = ctrl[Math.Min(i + 2, ctrl.Length - 1)];
                for (int k = 1; k <= 6; k++)
                {
                    float t = k / 6f;
                    var q = 0.5f * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (3 * p1 - p0 - 3 * p2 + p3) * t * t * t);
                    if (Vector3.DistanceSquared(q, pts[^1]) > 1e-8f) pts.Add(q);
                }
            }
            if (pts.Count < 2) throw new ArgumentException("'path' sin longitud");

            int seg = Segments;
            var rings = new Vector3[pts.Count][];
            var side = Vector3.Zero;
            for (int i = 0; i < pts.Count; i++)
            {
                var tan = Vector3.Normalize(pts[Math.Min(i + 1, pts.Count - 1)] - pts[Math.Max(i - 1, 0)]);
                side -= tan * Vector3.Dot(side, tan);
                if (side.LengthSquared() < 1e-6f)
                    side = Vector3.Cross(tan, MathF.Abs(tan.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
                side = Vector3.Normalize(side);
                var up = Vector3.Cross(tan, side);
                float r = float.Lerp(r0, r1, i / (pts.Count - 1f));
                rings[i] = new Vector3[seg];
                for (int s = 0; s < seg; s++)
                    rings[i][s] = pts[i] + (side * MathF.Cos(MathF.Tau * s / seg) + up * MathF.Sin(MathF.Tau * s / seg)) * r;
            }
            for (int s = 0; s < seg; s++)
            {
                int n = (s + 1) % seg;
                for (int i = 0; i + 1 < pts.Count; i++)
                    Quad(rings[i][s], rings[i][n], rings[i + 1][n], rings[i + 1][s], (pts[i] + pts[i + 1]) * 0.5f);
                Tri(pts[0], rings[0][s], rings[0][n], pts[1]);
                Tri(pts[^1], rings[^1][s], rings[^1][n], pts[^2]);
            }
        }

        public void Emit(MeshData data, in Matrix4x4 xf, Color color, bool smooth, float smoothAngle)
        {
            int n = _pos.Count;
            if (n == 0) return;
            bool mirrored = xf.GetDeterminant() < 0;

            var world = new Vector3[n];
            var face = new Vector3[n];
            for (int t = 0; t < n; t += 3)
            {
                var a = Vector3.Transform(_pos[t], xf);
                var b = Vector3.Transform(_pos[t + 1], xf);
                var c = Vector3.Transform(_pos[t + 2], xf);
                if (mirrored) (b, c) = (c, b);
                var fn = Vector3.Cross(b - a, c - a);
                fn = fn.LengthSquared() > 1e-20f ? Vector3.Normalize(fn) : Vector3.UnitY;
                world[t] = a;
                world[t + 1] = b;
                world[t + 2] = c;
                face[t] = face[t + 1] = face[t + 2] = fn;
            }

            var normals = face;
            if (smooth)
            {
                float cos = MathF.Cos(smoothAngle * MathUtil.Deg2Rad);
                var groups = new Dictionary<(int, int, int), List<int>>();
                for (int i = 0; i < n; i++)
                {
                    var k = Key(world[i]);
                    if (!groups.TryGetValue(k, out var list)) groups[k] = list = new List<int>(6);
                    list.Add(i);
                }
                normals = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    var sum = Vector3.Zero;
                    foreach (int j in groups[Key(world[i])])
                        if (Vector3.Dot(face[i], face[j]) >= cos) sum += face[j];
                    normals[i] = sum.LengthSquared() > 1e-20f ? Vector3.Normalize(sum) : face[i];
                }
            }
            for (int i = 0; i < n; i++) data.Add(world[i], normals[i], color);
        }

        static (int, int, int) Key(Vector3 p) =>
            ((int)MathF.Round(p.X * 10000), (int)MathF.Round(p.Y * 10000), (int)MathF.Round(p.Z * 10000));
    }
}
