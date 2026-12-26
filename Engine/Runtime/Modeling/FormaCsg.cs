using System.Numerics;

namespace OneScript.Modeling;

public enum CsgOp { Union, Subtract, Intersect }

public static class FormaCsg
{
    public const int MaxOperand = 20_000;

    readonly record struct D3(double X, double Y, double Z)
    {
        public D3(Vector3 v) : this(v.X, v.Y, v.Z) { }
        public static D3 operator +(D3 a, D3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static D3 operator -(D3 a, D3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static D3 operator *(D3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
        public static double Dot(D3 a, D3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static D3 Cross(D3 a, D3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public double Length() => Math.Sqrt(Dot(this, this));
        public Vector3 ToVector() => new((float)X, (float)Y, (float)Z);
    }

    readonly record struct Pt(D3 P, Vector2 Uv);

    sealed class Tri
    {
        public required D3 A, B, C, N, Min, Max;
        public D3 Ea, Eb, Ec;
        public required FormaFace Face;
        public int Va, Vb, Vc;

        public double Dist(D3 p) => D3.Dot(p - A, N);

        public bool Touches(Tri o, double e) =>
            Min.X <= o.Max.X + e && Max.X >= o.Min.X - e && Min.Y <= o.Max.Y + e && Max.Y >= o.Min.Y - e && Min.Z <= o.Max.Z + e && Max.Z >= o.Min.Z - e;
    }

    sealed class Tree
    {
        struct Node
        {
            public D3 Min, Max, Center, Area;
            public double Radius;
            public int Right, Start, Count;
        }

        readonly Tri[] _t;
        readonly List<Node> _nodes = new();

        public Tree(Tri[] source)
        {
            _t = (Tri[])source.Clone();
            Build(0, _t.Length);
        }

        static double Axis(D3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

        void Build(int start, int count)
        {
            D3 min = _t[start].Min, max = _t[start].Max, area = default, center = default;
            double total = 0;
            for (int i = start; i < start + count; i++)
            {
                var t = _t[i];
                min = new D3(Math.Min(min.X, t.Min.X), Math.Min(min.Y, t.Min.Y), Math.Min(min.Z, t.Min.Z));
                max = new D3(Math.Max(max.X, t.Max.X), Math.Max(max.Y, t.Max.Y), Math.Max(max.Z, t.Max.Z));
                var a = D3.Cross(t.B - t.A, t.C - t.A) * 0.5;
                double size = a.Length();
                area += a;
                center += (t.A + t.B + t.C) * (size / 3);
                total += size;
            }
            center = total > 0 ? center * (1 / total) : (min + max) * 0.5;
            var far = new D3(Math.Max(max.X - center.X, center.X - min.X), Math.Max(max.Y - center.Y, center.Y - min.Y), Math.Max(max.Z - center.Z, center.Z - min.Z));
            int id = _nodes.Count;
            var node = new Node { Min = min, Max = max, Center = center, Area = area, Radius = far.Length(), Start = start, Count = count };
            _nodes.Add(node);
            if (count <= 8) return;
            var extent = max - min;
            int axis = extent.X >= extent.Y && extent.X >= extent.Z ? 0 : extent.Y >= extent.Z ? 1 : 2;
            Array.Sort(_t, start, count, Comparer<Tri>.Create((a, b) => Axis(a.Min + a.Max, axis).CompareTo(Axis(b.Min + b.Max, axis))));
            int half = count / 2;
            Build(start, half);
            node.Right = _nodes.Count;
            node.Count = 0;
            Build(start + half, count - half);
            _nodes[id] = node;
        }

        public List<Tri>? Near(Tri t, double eps)
        {
            List<Tri>? found = null;
            Span<int> stack = stackalloc int[64];
            int top = 0;
            stack[top++] = 0;
            while (top > 0)
            {
                int id = stack[--top];
                var n = _nodes[id];
                if (t.Min.X > n.Max.X + eps || t.Max.X < n.Min.X - eps || t.Min.Y > n.Max.Y + eps || t.Max.Y < n.Min.Y - eps || t.Min.Z > n.Max.Z + eps || t.Max.Z < n.Min.Z - eps) continue;
                if (n.Count == 0)
                {
                    stack[top++] = n.Right;
                    stack[top++] = id + 1;
                    continue;
                }
                for (int i = n.Start; i < n.Start + n.Count; i++)
                    if (t.Touches(_t[i], eps)) (found ??= new()).Add(_t[i]);
            }
            return found;
        }

        public bool Inside(D3 p)
        {
            double sum = 0;
            Span<int> stack = stackalloc int[64];
            int top = 0;
            stack[top++] = 0;
            while (top > 0)
            {
                int id = stack[--top];
                var n = _nodes[id];
                var d = n.Center - p;
                double dist = d.Length();
                if (dist > n.Radius * 3)
                {
                    sum += D3.Dot(n.Area, d) / (dist * dist * dist) * 0.5;
                    continue;
                }
                if (n.Count == 0)
                {
                    stack[top++] = n.Right;
                    stack[top++] = id + 1;
                    continue;
                }
                for (int i = n.Start; i < n.Start + n.Count; i++)
                {
                    var t = _t[i];
                    D3 a = t.A - p, b = t.B - p, c = t.C - p;
                    double la = a.Length(), lb = b.Length(), lc = c.Length();
                    double num = D3.Dot(a, D3.Cross(b, c));
                    double den = la * lb * lc + D3.Dot(a, b) * lc + D3.Dot(b, c) * la + D3.Dot(c, a) * lb;
                    sum += Math.Atan2(num, den);
                }
            }
            return sum / Math.Tau > 0.5;
        }
    }

    static Tri[] Prepare(FormaMesh source)
    {
        var m = source.Triangulated();
        var list = new List<Tri>(m.F.Count);
        foreach (var f in m.F)
        {
            D3 a = new(m.V[f.V[0]]), b = new(m.V[f.V[1]]), c = new(m.V[f.V[2]]);
            var n = D3.Cross(b - a, c - a);
            double len = n.Length();
            if (len < 1e-15) continue;
            n *= 1 / len;
            list.Add(new Tri
            {
                A = a, B = b, C = c, N = n, Face = f, Va = f.V[0], Vb = f.V[1], Vc = f.V[2],
                Ea = Unit(D3.Cross(n, b - a)), Eb = Unit(D3.Cross(n, c - b)), Ec = Unit(D3.Cross(n, a - c)),
                Min = new D3(Math.Min(a.X, Math.Min(b.X, c.X)), Math.Min(a.Y, Math.Min(b.Y, c.Y)), Math.Min(a.Z, Math.Min(b.Z, c.Z))),
                Max = new D3(Math.Max(a.X, Math.Max(b.X, c.X)), Math.Max(a.Y, Math.Max(b.Y, c.Y)), Math.Max(a.Z, Math.Max(b.Z, c.Z)))
            });
        }
        if (list.Count > MaxOperand) throw new InvalidOperationException($"CSG admite hasta {MaxOperand} triangulos por pieza ({list.Count})");
        return list.ToArray();
    }

    static D3 Unit(D3 v)
    {
        double l = v.Length();
        return l > 0 ? v * (1 / l) : v;
    }

    public static FormaMesh Run(FormaMesh a, FormaMesh b, CsgOp op)
    {
        if (a.F.Count == 0 || b.F.Count == 0) throw new ArgumentException("CSG necesita dos piezas con geometria");
        if (a.OpenEdges() > 0 || b.OpenEdges() > 0) throw new ArgumentException("CSG necesita piezas cerradas (sin agujeros en la malla)");
        var ta = Prepare(a);
        var tb = Prepare(b);
        double eps = Math.Max(a.Tolerance(), b.Tolerance());

        var result = new FormaMesh();
        var paint = a.F.FirstOrDefault(f => f.Color != null)?.Color;
        Collect(ta, tb, eps, op, true, result, null);
        Collect(tb, ta, eps, op, false, result, paint);
        if (result.F.Count == 0) throw new ArgumentException(op == CsgOp.Intersect ? "intersect: las piezas no se tocan" : "La operacion deja la pieza vacia");
        float weld = (float)eps * 1.5f;
        result.Weld(weld);
        result.FixTJunctions(weld * 2f);
        result.FillSlits(weld * 40f);
        result.MergeCoplanar();
        result.CheckSize();
        return result;
    }

    static void Collect(Tri[] source, Tri[] other, double eps, CsgOp op, bool first, FormaMesh result, Raylib_cs.Color? paint)
    {
        var tree = new Tree(other);
        var hits = new List<Tri>?[source.Length];
        Parallel.For(0, source.Length, i => hits[i] = tree.Near(source[i], eps));

        var group = new int[source.Length];
        for (int i = 0; i < group.Length; i++) group[i] = i;
        int Root(int i)
        {
            while (group[i] != i) i = group[i] = group[group[i]];
            return i;
        }
        var edges = new Dictionary<(int, int), int>();
        for (int i = 0; i < source.Length; i++)
        {
            if (hits[i] != null) continue;
            var t = source[i];
            foreach (var (p, q) in new[] { (t.Va, t.Vb), (t.Vb, t.Vc), (t.Vc, t.Va) })
            {
                var k = FormaMesh.Key(p, q);
                if (edges.TryGetValue(k, out int j)) group[Root(i)] = Root(j);
                else edges[k] = i;
            }
        }
        var roots = new List<int>();
        for (int i = 0; i < source.Length; i++)
            if (hits[i] == null && Root(i) == i) roots.Add(i);
        var keepRoot = new bool[source.Length];
        Parallel.ForEach(roots, i =>
        {
            var t = source[i];
            keepRoot[i] = Keep(op, first, tree.Inside((t.A + t.B + t.C) * (1.0 / 3)) ? 1 : 0);
        });

        var pieces = new List<Pt[]>?[source.Length];
        var whole = new bool[source.Length];
        Parallel.For(0, source.Length, i =>
        {
            var t = source[i];
            if (hits[i] is not { } near)
            {
                whole[i] = keepRoot[Root2(group, i)];
                return;
            }
            var frags = Split(t, near, eps);
            var kept = new List<Pt[]>();
            foreach (var f in frags)
            {
                var c = Centroid(f);
                if (Keep(op, first, Classify(c, t, near, tree, eps))) kept.Add(f);
            }
            if (kept.Count == frags.Count) whole[i] = true;
            else if (kept.Count > 0) pieces[i] = kept;
        });

        bool flip = op == CsgOp.Subtract && !first;
        for (int i = 0; i < source.Length; i++)
        {
            var t = source[i];
            if (whole[i])
            {
                var uv = t.Face.Uv;
                Emit(new[] { new Pt(t.A, uv?[0] ?? default), new Pt(t.B, uv?[1] ?? default), new Pt(t.C, uv?[2] ?? default) });
            }
            else if (pieces[i] is { } list)
                foreach (var p in list) Emit(p);

            void Emit(Pt[] p)
            {
                var v = new int[p.Length];
                for (int k = 0; k < p.Length; k++)
                {
                    v[k] = result.V.Count;
                    result.V.Add(p[k].P.ToVector());
                }
                var face = t.Face.Like(v, t.Face.Uv == null ? null : Array.ConvertAll(p, x => x.Uv));
                face.Color ??= paint;
                if (flip) face.Flip();
                result.F.Add(face);
            }
        }
    }

    static int Root2(int[] group, int i)
    {
        while (group[i] != i) i = group[i];
        return i;
    }

    static bool Keep(CsgOp op, bool first, int side) => op switch
    {
        CsgOp.Union => side == 0 || (first && side == 2),
        CsgOp.Intersect => side == 1 || (first && side == 2),
        _ => first ? side is 0 or 3 : side == 1
    };

    static D3 Centroid(Pt[] p)
    {
        D3 sum = default;
        double total = 0;
        for (int i = 1; i + 1 < p.Length; i++)
        {
            double area = D3.Cross(p[i].P - p[0].P, p[i + 1].P - p[0].P).Length();
            sum += (p[0].P + p[i].P + p[i + 1].P) * (area / 3);
            total += area;
        }
        return total > 0 ? sum * (1 / total) : p[0].P;
    }

    static int Classify(D3 c, Tri t, List<Tri> near, Tree other, double eps)
    {
        foreach (var o in near)
        {
            double d = D3.Dot(o.N, t.N);
            if (Math.Abs(d) < 0.99999 || Math.Abs(o.Dist(c)) > eps * 2) continue;
            if (D3.Dot(c - o.A, o.Ea) < -eps || D3.Dot(c - o.B, o.Eb) < -eps || D3.Dot(c - o.C, o.Ec) < -eps) continue;
            return d > 0 ? 2 : 3;
        }
        return other.Inside(c) ? 1 : 0;
    }

    static List<Pt[]> Split(Tri t, List<Tri> near, double eps)
    {
        var uv = t.Face.Uv;
        var frags = new List<Pt[]> { new[] { new Pt(t.A, uv?[0] ?? default), new Pt(t.B, uv?[1] ?? default), new Pt(t.C, uv?[2] ?? default) } };
        var next = new List<Pt[]>();
        var pieces = new List<Pt[]>();
        foreach (var o in near)
        {
            double da = o.Dist(t.A), db = o.Dist(t.B), dc = o.Dist(t.C);
            bool coplanar = Math.Abs(da) <= eps && Math.Abs(db) <= eps && Math.Abs(dc) <= eps;
            if (!coplanar)
            {
                if ((da >= -eps && db >= -eps && dc >= -eps) || (da <= eps && db <= eps && dc <= eps)) continue;
                double ea = t.Dist(o.A), eb = t.Dist(o.B), ec = t.Dist(o.C);
                if ((ea > eps && eb > eps && ec > eps) || (ea < -eps && eb < -eps && ec < -eps)) continue;
            }
            next.Clear();
            foreach (var f in frags)
            {
                if (coplanar)
                {
                    var rest = f;
                    pieces.Clear();
                    foreach (var (p, n) in new[] { (o.A, o.Ea), (o.B, o.Eb), (o.C, o.Ec) })
                    {
                        Cut(rest, p, n, eps, out var inside, out var outside);
                        if (outside != null) pieces.Add(outside);
                        rest = inside!;
                        if (inside == null) break;
                    }
                    if (rest == null) next.Add(f);
                    else
                    {
                        next.AddRange(pieces);
                        next.Add(rest);
                    }
                }
                else if (Crosses(f, o, eps))
                {
                    Cut(f, o.A, o.N, eps, out var above, out var below);
                    if (above != null) next.Add(above);
                    if (below != null) next.Add(below);
                    if (above == null && below == null) next.Add(f);
                }
                else next.Add(f);
            }
            (frags, next) = (next, frags);
            if (frags.Count > 4096) throw new InvalidOperationException("CSG: demasiados cortes en una sola cara; simplifica la pieza");
        }
        return frags;
    }

    static bool Crosses(Pt[] f, Tri o, double eps)
    {
        D3 p = default, q = default;
        int found = 0;
        for (int i = 0; i < f.Length; i++)
        {
            D3 a = f[i].P, b = f[(i + 1) % f.Length].P;
            double da = o.Dist(a), db = o.Dist(b);
            D3 hit;
            if (Math.Abs(da) <= eps) hit = a;
            else if ((da > eps && db < -eps) || (da < -eps && db > eps)) hit = a + (b - a) * (da / (da - db));
            else continue;
            if (found == 0) p = q = hit;
            else if ((hit - p).Length() > (q - p).Length()) q = hit;
            found++;
        }
        if (found < 2) return false;
        double t0 = 0, t1 = 1, length = (q - p).Length();
        if (length <= eps) return false;
        if (!Clip(o.A, o.Ea) || !Clip(o.B, o.Eb) || !Clip(o.C, o.Ec)) return false;
        return (t1 - t0) * length > eps * 0.5;

        bool Clip(D3 at, D3 n)
        {
            double a = D3.Dot(p - at, n), b = D3.Dot(q - at, n);
            if (a < 0 && b < 0) return false;
            if (a >= 0 && b >= 0) return true;
            double t = a / (a - b);
            if (a < 0) t0 = Math.Max(t0, t);
            else t1 = Math.Min(t1, t);
            return t0 < t1;
        }
    }

    static void Cut(Pt[] f, D3 at, D3 n, double eps, out Pt[]? inside, out Pt[]? outside)
    {
        var a = new List<Pt>(f.Length + 1);
        var b = new List<Pt>(f.Length + 1);
        bool pos = false, neg = false;
        for (int i = 0; i < f.Length; i++)
        {
            var p = f[i];
            var q = f[(i + 1) % f.Length];
            double dp = D3.Dot(p.P - at, n), dq = D3.Dot(q.P - at, n);
            if (dp >= -eps) a.Add(p);
            if (dp <= eps) b.Add(p);
            pos |= dp > eps;
            neg |= dp < -eps;
            if (!((dp > eps && dq < -eps) || (dp < -eps && dq > eps))) continue;
            double t = dp / (dp - dq);
            var c = new Pt(p.P + (q.P - p.P) * t, Vector2.Lerp(p.Uv, q.Uv, (float)t));
            a.Add(c);
            b.Add(c);
        }
        inside = pos ? neg ? a.ToArray() : f : null;
        outside = neg ? pos ? b.ToArray() : f : null;
        if (inside is { Length: < 3 }) inside = null;
        if (outside is { Length: < 3 }) outside = null;
    }
}
