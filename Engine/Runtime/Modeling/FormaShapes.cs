using System.Numerics;
using OneScript.Core;

namespace OneScript.Modeling;

public enum PathCurve { Catmull, Bezier, Linear }

public static class FormaShapes
{
    public const int MaxSegments = 128;

    public static FormaMesh Box(Vector3 size)
    {
        var h = Vector3.Abs(size) * 0.5f;
        if (MathF.Min(h.X, MathF.Min(h.Y, h.Z)) <= 0) throw new ArgumentException("box necesita medidas mayores que 0");
        var m = new FormaMesh();
        for (int i = 0; i < 8; i++) m.V.Add(new Vector3((i & 1) == 0 ? -h.X : h.X, (i & 2) == 0 ? -h.Y : h.Y, (i & 4) == 0 ? -h.Z : h.Z));
        Face(0, 4, 6, 2, size.Z, size.Y);
        Face(5, 1, 3, 7, size.Z, size.Y);
        Face(0, 1, 5, 4, size.X, size.Z);
        Face(6, 7, 3, 2, size.X, size.Z);
        Face(1, 0, 2, 3, size.X, size.Y);
        Face(4, 5, 7, 6, size.X, size.Y);
        return m;

        void Face(int a, int b, int c, int d, float u, float v) =>
            m.F.Add(new FormaFace(new[] { a, b, c, d }, new Vector2[] { new(0, 0), new(MathF.Abs(u), 0), new(MathF.Abs(u), MathF.Abs(v)), new(0, MathF.Abs(v)) }));
    }

    public static FormaMesh Sphere(float r, int segments)
    {
        int rings = Math.Max(4, segments / 2);
        var p = new Vector2[rings + 1];
        for (int i = 0; i <= rings; i++)
        {
            float a = MathF.PI * i / rings - MathF.PI / 2;
            p[i] = i == 0 || i == rings ? new Vector2(0, MathF.Sin(a) * r) : new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r);
        }
        return Lathe(p, segments, 360f, 0f);
    }

    public static FormaMesh Capsule(float r, float height, int segments)
    {
        float half = MathF.Max(height * 0.5f - r, 0f);
        int q = Math.Max(3, segments / 4);
        var p = new List<Vector2>();
        for (int i = 0; i <= q; i++)
        {
            float a = -MathF.PI / 2 + MathF.PI / 2 * i / q;
            p.Add(new Vector2(i == 0 ? 0 : MathF.Cos(a) * r, MathF.Sin(a) * r - half));
        }
        for (int i = half > 0 ? 0 : 1; i <= q; i++)
        {
            float a = MathF.PI / 2 * i / q;
            p.Add(new Vector2(i == q ? 0 : MathF.Cos(a) * r, MathF.Sin(a) * r + half));
        }
        return Lathe(p, segments, 360f, 0f);
    }

    public static FormaMesh Frustum(float bottom, float top, float height, int segments, bool flat = false)
    {
        var m = Lathe(new Vector2[] { new(bottom, -height * 0.5f), new(top, height * 0.5f) }, segments, 360f, 0f);
        if (flat) foreach (var f in m.F) f.Smooth = 0f;
        return m;
    }

    public static FormaMesh Torus(float radius, float tube, int segments, int sides)
    {
        var p = new Vector2[sides + 1];
        for (int i = 0; i < sides; i++) p[i] = new Vector2(radius + tube * MathF.Cos(MathF.Tau * i / sides), tube * MathF.Sin(MathF.Tau * i / sides));
        p[sides] = p[0];
        return Lathe(p, segments, 360f, 0f);
    }

    public static FormaMesh Lathe(IReadOnlyList<Vector2> input, int segments, float angle, float start)
    {
        segments = Math.Clamp(segments, 3, MaxSegments);
        if (input.Count is < 2 or > 256) throw new ArgumentException("lathe necesita un perfil de 2 a 256 puntos [radio, altura]");
        var p = new List<Vector2>();
        float max = 0;
        foreach (var q in input)
        {
            if (q.X < -1e-6f) throw new ArgumentException("lathe: los radios del perfil no pueden ser negativos");
            var c = new Vector2(q.X < 1e-6f ? 0 : q.X, q.Y);
            max = MathF.Max(max, c.X);
            if (p.Count == 0 || Vector2.DistanceSquared(p[^1], c) > 1e-12f) p.Add(c);
        }
        if (max <= 0 || p.Count < 2) throw new ArgumentException("lathe: el perfil no tiene radio");
        bool closed = p.Count > 3 && Vector2.DistanceSquared(p[0], p[^1]) < 1e-12f;
        if (closed) p.RemoveAt(p.Count - 1);
        bool full = MathF.Abs(angle) >= 359.99f;
        if (!full && MathF.Abs(angle) < 1f) throw new ArgumentException("lathe: angle debe estar entre 1 y 360 grados");
        if (!full && !closed)
        {
            if (p[0].X > 0) p.Insert(0, new Vector2(0, p[0].Y));
            if (p[^1].X > 0) p.Add(new Vector2(0, p[^1].Y));
        }

        int n = p.Count, columns = full ? segments : segments + 1;
        float sweep = (full ? 360f : angle) * MathUtil.Deg2Rad, from = start * MathUtil.Deg2Rad;
        float around = MathF.Max(1f, MathF.Round(MathF.Tau * max)) * MathF.Abs(sweep) / MathF.Tau;
        var m = new FormaMesh();
        var id = new int[n, columns + 1];
        for (int i = 0; i < n; i++)
        {
            int axis = -1;
            for (int s = 0; s < columns; s++)
            {
                if (p[i].X <= 0)
                {
                    if (axis < 0)
                    {
                        axis = m.V.Count;
                        m.V.Add(new Vector3(0, p[i].Y, 0));
                    }
                    id[i, s] = axis;
                    continue;
                }
                float a = from + sweep * s / segments;
                id[i, s] = m.V.Count;
                m.V.Add(new Vector3(p[i].X * MathF.Cos(a), p[i].Y, p[i].X * MathF.Sin(a)));
            }
            id[i, columns] = id[i, 0];
        }

        var length = new float[n + 1];
        for (int i = 1; i <= n; i++) length[i] = length[i - 1] + Vector2.Distance(p[i - 1], p[i % n]);
        int spans = closed ? n : n - 1;
        for (int i = 0; i < spans; i++)
        {
            int j = (i + 1) % n;
            if (p[i].X <= 0 && p[j].X <= 0) continue;
            for (int s = 0; s < segments; s++)
            {
                float u0 = around * s / segments, u1 = around * (s + 1) / segments, um = (u0 + u1) * 0.5f;
                bool lo = p[i].X <= 0, hi = p[j].X <= 0;
                if (lo) m.F.Add(new FormaFace(new[] { id[i, s], id[j, s], id[j, s + 1] }, new Vector2[] { new(um, length[i]), new(u0, length[i + 1]), new(u1, length[i + 1]) }));
                else if (hi) m.F.Add(new FormaFace(new[] { id[i, s], id[j, s], id[i, s + 1] }, new Vector2[] { new(u0, length[i]), new(um, length[i + 1]), new(u1, length[i]) }));
                else m.F.Add(new FormaFace(new[] { id[i, s], id[j, s], id[j, s + 1], id[i, s + 1] }, new Vector2[] { new(u0, length[i]), new(u0, length[i + 1]), new(u1, length[i + 1]), new(u1, length[i]) }));
            }
        }

        if (full && !closed)
        {
            if (p[0].X > 0) Cap(0, false);
            if (p[^1].X > 0) Cap(n - 1, true);
        }
        else if (!full)
        {
            var a = new int[n];
            var b = new int[n];
            var uv = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                a[n - 1 - i] = id[i, 0];
                b[i] = id[i, segments];
                uv[i] = p[i];
            }
            m.F.Add(new FormaFace(b, uv));
            m.F.Add(new FormaFace(a, uv.Reverse().ToArray()));
        }
        return Oriented(m);

        void Cap(int ring, bool top)
        {
            var v = new int[segments];
            var uv = new Vector2[segments];
            for (int s = 0; s < segments; s++)
            {
                int k = top ? segments - 1 - s : s;
                v[s] = id[ring, k];
                uv[s] = new Vector2(m.V[v[s]].X, m.V[v[s]].Z);
            }
            m.F.Add(new FormaFace(v, uv));
        }
    }

    static FormaMesh Oriented(FormaMesh m)
    {
        m.Clean();
        if (m.Volume() < 0) m.FlipAll();
        return m;
    }

    public static Vector2[] Section(string name, float radius, int segments)
    {
        int n = name switch { "circle" or "circulo" => segments, "square" or "cuadrado" => 4, "hex" => 6, "triangle" => 3, "flat" or "plano" => 4, _ => 0 };
        if (n == 0) throw new ArgumentException($"seccion desconocida '{name}' (circle, square, hex, triangle, flat o una lista de puntos [x,y])");
        if (name is "flat" or "plano") return new Vector2[] { new(-radius, -radius * 0.2f), new(radius, -radius * 0.2f), new(radius, radius * 0.2f), new(-radius, radius * 0.2f) };
        float offset = n == 4 ? MathF.PI / 4 : 0, scale = n == 4 ? MathF.Sqrt(2f) : 1f;
        var p = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            float a = MathF.Tau * i / n + offset;
            p[i] = new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius * scale;
        }
        return p;
    }

    public static List<Vector3> SamplePath(IReadOnlyList<Vector3> p, PathCurve curve, int steps, bool closed)
    {
        steps = Math.Clamp(steps, 1, 64);
        var pts = new List<Vector3>();
        void Add(Vector3 q)
        {
            if (pts.Count == 0 || Vector3.DistanceSquared(pts[^1], q) > 1e-10f) pts.Add(q);
        }

        if (curve == PathCurve.Linear || p.Count == 2)
        {
            foreach (var q in p) Add(q);
        }
        else if (curve == PathCurve.Bezier)
        {
            if (p.Count == 3)
            {
                for (int k = 0; k <= steps; k++)
                {
                    float t = k / (float)steps, s = 1 - t;
                    Add(p[0] * s * s + p[1] * 2 * s * t + p[2] * t * t);
                }
            }
            else
            {
                if ((p.Count - 1) % 3 != 0) throw new ArgumentException("bezier necesita 3 puntos (cuadratica) o 4, 7, 10... (cubicas encadenadas: ancla, control, control, ancla)");
                for (int i = 0; i + 3 < p.Count; i += 3)
                    for (int k = 0; k <= steps; k++)
                    {
                        float t = k / (float)steps, s = 1 - t;
                        Add(p[i] * s * s * s + p[i + 1] * 3 * s * s * t + p[i + 2] * 3 * s * t * t + p[i + 3] * t * t * t);
                    }
            }
        }
        else
        {
            int n = p.Count, spans = closed ? n : n - 1;
            for (int i = 0; i < spans; i++)
            {
                Vector3 b = p[i], c = p[(i + 1) % n];
                var a = closed ? p[(i + n - 1) % n] : i > 0 ? p[i - 1] : b * 2 - c;
                var d = closed ? p[(i + 2) % n] : i + 2 < n ? p[i + 2] : c * 2 - b;
                for (int k = 0; k <= steps; k++) Add(Catmull(a, b, c, d, k / (float)steps));
            }
        }
        if (closed && pts.Count > 2 && Vector3.DistanceSquared(pts[0], pts[^1]) < 1e-10f) pts.RemoveAt(pts.Count - 1);
        return pts;
    }

    static Vector3 Catmull(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u)
    {
        float t1 = MathF.Sqrt(MathF.Max(Vector3.Distance(a, b), 1e-4f));
        float t2 = t1 + MathF.Sqrt(MathF.Max(Vector3.Distance(b, c), 1e-4f));
        float t3 = t2 + MathF.Sqrt(MathF.Max(Vector3.Distance(c, d), 1e-4f));
        if (u <= 0) return b;
        if (u >= 1) return c;
        float t = t1 + (t2 - t1) * u;
        var a1 = a * ((t1 - t) / t1) + b * (t / t1);
        var a2 = b * ((t2 - t) / (t2 - t1)) + c * ((t - t1) / (t2 - t1));
        var a3 = c * ((t3 - t) / (t3 - t2)) + d * ((t - t2) / (t3 - t2));
        var b1 = a1 * ((t2 - t) / t2) + a2 * (t / t2);
        var b2 = a2 * ((t3 - t) / (t3 - t1)) + a3 * ((t - t1) / (t3 - t1));
        return b1 * ((t2 - t) / (t2 - t1)) + b2 * ((t - t1) / (t2 - t1));
    }

    public static (Vector3 Tangent, Vector3 Side)[] Frames(IReadOnlyList<Vector3> p, bool closed)
    {
        int n = p.Count;
        var frames = new (Vector3 Tangent, Vector3 Side)[n];
        for (int i = 0; i < n; i++)
        {
            Vector3 before = closed ? p[(i + n - 1) % n] : p[Math.Max(i - 1, 0)], after = closed ? p[(i + 1) % n] : p[Math.Min(i + 1, n - 1)];
            Vector3 a = p[i] - before, b = after - p[i];
            if (a.LengthSquared() > 0) a = Vector3.Normalize(a);
            if (b.LengthSquared() > 0) b = Vector3.Normalize(b);
            var t = a + b;
            frames[i].Tangent = Vector3.Normalize(t.LengthSquared() > 1e-8f ? t : b);
        }
        var first = frames[0].Tangent;
        var side = Vector3.Cross(Vector3.UnitY, first);
        if (side.LengthSquared() < 1e-4f) side = Vector3.UnitX - first * first.X;
        frames[0].Side = Vector3.Normalize(side);
        for (int i = 0; i + 1 < n; i++) frames[i + 1].Side = Transport(p[i], p[i + 1], frames[i].Tangent, frames[i + 1].Tangent, frames[i].Side);
        if (!closed) return frames;

        var back = Transport(p[n - 1], p[0], frames[n - 1].Tangent, first, frames[n - 1].Side);
        float gap = MathF.Atan2(Vector3.Dot(Vector3.Cross(back, frames[0].Side), first), Vector3.Dot(back, frames[0].Side));
        for (int i = 1; i < n; i++)
            frames[i].Side = Vector3.Transform(frames[i].Side, Quaternion.CreateFromAxisAngle(frames[i].Tangent, gap * i / n));
        return frames;
    }

    static Vector3 Transport(Vector3 p0, Vector3 p1, Vector3 t0, Vector3 t1, Vector3 r)
    {
        var v1 = p1 - p0;
        float c1 = Vector3.Dot(v1, v1);
        if (c1 < 1e-14f) return r;
        var rl = r - v1 * (2 / c1 * Vector3.Dot(v1, r));
        var tl = t0 - v1 * (2 / c1 * Vector3.Dot(v1, t0));
        var v2 = t1 - tl;
        float c2 = Vector3.Dot(v2, v2);
        var side = c2 < 1e-14f ? rl : rl - v2 * (2 / c2 * Vector3.Dot(v2, rl));
        side -= t1 * Vector3.Dot(side, t1);
        return Vector3.Normalize(side);
    }

    public static FormaMesh Sweep(IReadOnlyList<Vector2> section, IReadOnlyList<Vector3> path, PathCurve curve = PathCurve.Catmull, int steps = 8, IReadOnlyList<float>? scale = null, float twist = 0f, bool closed = false)
    {
        if (section.Count is < 3 or > 256) throw new ArgumentException("sweep necesita una seccion de 3 a 256 puntos [x, y]");
        if (path.Count is < 2 or > 128) throw new ArgumentException("sweep necesita un path de 2 a 128 puntos [x, y, z]");
        var pts = SamplePath(path, curve, steps, closed);
        if (pts.Count < (closed ? 3 : 2)) throw new ArgumentException("sweep: el path no tiene longitud");
        int n = pts.Count, k = section.Count;
        new FormaMesh().CheckSize(n * k * 2);
        var frames = Frames(pts, closed);
        var length = new float[n + 1];
        for (int i = 1; i <= n; i++) length[i] = length[i - 1] + Vector3.Distance(pts[i - 1], pts[i % n]);
        float total = closed ? length[n] : length[n - 1];
        var around = new float[k + 1];
        for (int i = 1; i <= k; i++) around[i] = around[i - 1] + Vector2.Distance(section[i - 1], section[i % k]);
        float repeat = MathF.Max(1f, MathF.Round(around[k])) / MathF.Max(around[k], 1e-6f);
        if (closed) twist = MathF.Round(twist / 360f) * 360f;

        var m = new FormaMesh();
        for (int i = 0; i < n; i++)
        {
            float t = length[i] / total, s = ScaleAt(scale, t);
            var (tangent, side) = frames[i];
            if (twist != 0) side = Vector3.Transform(side, Quaternion.CreateFromAxisAngle(tangent, twist * t * MathUtil.Deg2Rad));
            var up = Vector3.Cross(tangent, side);
            float miter = 1f;
            var bend = Vector3.Zero;
            if (curve == PathCurve.Linear && (closed || (i > 0 && i < n - 1)))
            {
                var inside = Vector3.Normalize(pts[i] - pts[(i + n - 1) % n]);
                float cos = MathF.Max(Vector3.Dot(inside, tangent), 0.35f);
                miter = 1f / cos;
                bend = inside - tangent * Vector3.Dot(inside, tangent);
                if (bend.LengthSquared() > 1e-8f) bend = Vector3.Normalize(bend);
                else miter = 1f;
            }
            foreach (var q in section)
            {
                var o = (side * q.X + up * q.Y) * s;
                if (miter > 1f) o += bend * Vector3.Dot(o, bend) * (miter - 1f);
                m.V.Add(pts[i] + o);
            }
        }
        int spans = closed ? n : n - 1;
        for (int i = 0; i < spans; i++)
        {
            int a = i * k, b = (i + 1) % n * k;
            for (int s = 0; s < k; s++)
            {
                int e = (s + 1) % k;
                float u0 = around[s] * repeat, u1 = around[s + 1] * repeat;
                m.F.Add(new FormaFace(new[] { a + s, a + e, b + e, b + s }, new Vector2[] { new(u0, length[i]), new(u1, length[i]), new(u1, length[i + 1]), new(u0, length[i + 1]) }));
            }
        }
        if (!closed)
        {
            var first = new int[k];
            var last = new int[k];
            for (int s = 0; s < k; s++)
            {
                first[s] = k - 1 - s;
                last[s] = (n - 1) * k + s;
            }
            var uv = section.ToArray();
            m.F.Add(new FormaFace(last, uv));
            m.F.Add(new FormaFace(first, uv.Reverse().ToArray()));
        }
        m.Weld(m.Tolerance());
        return Oriented(m);
    }

    static float ScaleAt(IReadOnlyList<float>? scale, float t)
    {
        if (scale == null || scale.Count == 0) return 1f;
        if (scale.Count == 1) return scale[0];
        float x = Math.Clamp(t, 0f, 1f) * (scale.Count - 1);
        int i = Math.Min((int)x, scale.Count - 2);
        return MathF.Max(0f, scale[i] + (scale[i + 1] - scale[i]) * (x - i));
    }
}
