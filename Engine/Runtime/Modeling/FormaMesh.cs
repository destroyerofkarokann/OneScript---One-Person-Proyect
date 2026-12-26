using System.Numerics;
using Raylib_cs;

namespace OneScript.Modeling;

public sealed class FormaFace
{
    public int[] V;
    public Vector2[]? Uv;
    public Color? Color;
    public float Smooth = -1f;

    public FormaFace(int[] v, Vector2[]? uv = null)
    {
        V = v;
        Uv = uv;
    }

    public FormaFace Like(int[] v, Vector2[]? uv = null) => new(v, uv) { Color = Color, Smooth = Smooth };

    public FormaFace Copy() => Like((int[])V.Clone(), (Vector2[]?)Uv?.Clone());

    public void Flip()
    {
        Array.Reverse(V);
        if (Uv != null) Array.Reverse(Uv);
    }
}

public sealed class FormaMesh
{
    public const int MaxTriangles = 60_000;
    public const float SharpAngle = 30f;

    public List<Vector3> V = new();
    public List<FormaFace> F = new();
    public Dictionary<(int, int), float> Crease = new();

    public static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);

    public int TriangleCount
    {
        get
        {
            int n = 0;
            foreach (var f in F) n += f.V.Length - 2;
            return n;
        }
    }

    public (Vector3 Min, Vector3 Max) Bounds()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var f in F)
            foreach (int i in f.V)
            {
                min = Vector3.Min(min, V[i]);
                max = Vector3.Max(max, V[i]);
            }
        return F.Count == 0 ? (Vector3.Zero, Vector3.Zero) : (min, max);
    }

    public float Tolerance()
    {
        var (min, max) = Bounds();
        return MathF.Max((max - min).Length() * 4e-6f, 1e-6f);
    }

    public FormaMesh Clone()
    {
        var m = new FormaMesh { V = new List<Vector3>(V), Crease = new Dictionary<(int, int), float>(Crease) };
        m.F.Capacity = F.Count;
        foreach (var f in F) m.F.Add(f.Copy());
        return m;
    }

    public void Append(FormaMesh o)
    {
        int offset = V.Count;
        V.AddRange(o.V);
        foreach (var f in o.F)
        {
            var c = f.Copy();
            for (int i = 0; i < c.V.Length; i++) c.V[i] += offset;
            F.Add(c);
        }
        foreach (var (k, s) in o.Crease) Crease[(k.Item1 + offset, k.Item2 + offset)] = s;
    }

    public void CheckSize(int triangles = -1)
    {
        if (triangles < 0) triangles = TriangleCount;
        if (triangles > MaxTriangles) throw new InvalidOperationException($"La forma supera {MaxTriangles} triangulos ({triangles}); baja segments, steps o niveles");
    }

    public void FlipAll()
    {
        foreach (var f in F) f.Flip();
    }

    public Vector3 AreaVector(FormaFace f)
    {
        var sum = Vector3.Zero;
        var o = V[f.V[0]];
        for (int i = 1; i + 1 < f.V.Length; i++) sum += Vector3.Cross(V[f.V[i]] - o, V[f.V[i + 1]] - o);
        return sum * 0.5f;
    }

    public Vector3 Normal(FormaFace f)
    {
        var a = AreaVector(f);
        float len = a.Length();
        return len > 1e-14f ? a / len : Vector3.Zero;
    }

    public Vector3 Center(FormaFace f)
    {
        var sum = Vector3.Zero;
        foreach (int i in f.V) sum += V[i];
        return sum / f.V.Length;
    }

    public double Volume()
    {
        double sum = 0;
        var (min, max) = Bounds();
        var o = (min + max) * 0.5f;
        foreach (var f in F)
        {
            var a = V[f.V[0]] - o;
            for (int i = 1; i + 1 < f.V.Length; i++) sum += Vector3.Dot(a, Vector3.Cross(V[f.V[i]] - o, V[f.V[i + 1]] - o));
        }
        return sum / 6;
    }

    public Dictionary<(int, int), int> Directed()
    {
        var d = new Dictionary<(int, int), int>(F.Count * 4);
        for (int f = 0; f < F.Count; f++)
        {
            var v = F[f].V;
            for (int i = 0; i < v.Length; i++) d[(v[i], v[(i + 1) % v.Length])] = f;
        }
        return d;
    }

    public int OpenEdges()
    {
        var count = new Dictionary<(int, int), int>();
        foreach (var f in F)
            for (int i = 0; i < f.V.Length; i++)
            {
                int a = f.V[i], b = f.V[(i + 1) % f.V.Length];
                var k = Key(a, b);
                count[k] = count.GetValueOrDefault(k) + (a < b ? 1 : -1);
            }
        int open = 0;
        foreach (var c in count.Values) open += Math.Abs(c);
        return open;
    }

    public Vector3[] Normals()
    {
        var n = new Vector3[F.Count];
        for (int i = 0; i < n.Length; i++) n[i] = Normal(F[i]);
        return n;
    }

    public void Transform(in Matrix4x4 m)
    {
        for (int i = 0; i < V.Count; i++) V[i] = Vector3.Transform(V[i], m);
        if (m.GetDeterminant() < 0) FlipAll();
    }

    public void Weld(float eps)
    {
        var map = new int[V.Count];
        var points = new List<Vector3>(V.Count);
        var grid = new Dictionary<(int, int, int), int>(V.Count);
        var next = new List<int>(V.Count);
        float cell = eps * 2f;
        float eps2 = eps * eps;
        for (int i = 0; i < V.Count; i++)
        {
            var p = V[i];
            int cx = (int)MathF.Floor(p.X / cell), cy = (int)MathF.Floor(p.Y / cell), cz = (int)MathF.Floor(p.Z / cell);
            int hit = -1;
            float best = eps2;
            for (int x = -1; x <= 1; x++)
                for (int y = -1; y <= 1; y++)
                    for (int z = -1; z <= 1; z++)
                    {
                        if (!grid.TryGetValue((cx + x, cy + y, cz + z), out int k)) continue;
                        for (; k >= 0; k = next[k])
                        {
                            float d = Vector3.DistanceSquared(points[k], p);
                            if (d > best) continue;
                            best = d;
                            hit = k;
                        }
                    }
            if (hit < 0)
            {
                hit = points.Count;
                points.Add(p);
                next.Add(grid.TryGetValue((cx, cy, cz), out int head) ? head : -1);
                grid[(cx, cy, cz)] = hit;
            }
            map[i] = hit;
        }
        V = points;
        Remap(map);
        Clean();
    }

    void Remap(int[] map)
    {
        foreach (var f in F)
            for (int i = 0; i < f.V.Length; i++) f.V[i] = map[f.V[i]];
        var crease = new Dictionary<(int, int), float>(Crease.Count);
        foreach (var (k, s) in Crease)
            if (map[k.Item1] >= 0 && map[k.Item2] >= 0 && map[k.Item1] != map[k.Item2]) crease[Key(map[k.Item1], map[k.Item2])] = s;
        Crease = crease;
    }

    public void Clean()
    {
        var keep = new List<FormaFace>(F.Count);
        var v = new List<int>();
        var uv = new List<Vector2>();
        foreach (var f in F)
        {
            v.Clear();
            uv.Clear();
            for (int i = 0; i < f.V.Length; i++)
            {
                if (v.Count > 0 && v[^1] == f.V[i]) continue;
                v.Add(f.V[i]);
                if (f.Uv != null) uv.Add(f.Uv[i]);
            }
            for (bool again = true; again && v.Count > 2;)
            {
                again = false;
                if (v[0] == v[^1])
                {
                    v.RemoveAt(v.Count - 1);
                    if (f.Uv != null) uv.RemoveAt(uv.Count - 1);
                    again = true;
                    continue;
                }
                for (int i = 0; i < v.Count && v.Count > 2; i++)
                {
                    if (v[(i + v.Count - 1) % v.Count] != v[(i + 1) % v.Count]) continue;
                    int j = (i + 1) % v.Count;
                    v.RemoveAt(Math.Max(i, j));
                    v.RemoveAt(Math.Min(i, j));
                    if (f.Uv != null)
                    {
                        uv.RemoveAt(Math.Max(i, j));
                        uv.RemoveAt(Math.Min(i, j));
                    }
                    again = true;
                    break;
                }
            }
            if (v.Count < 3) continue;
            if (v.Count != f.V.Length)
            {
                f.V = v.ToArray();
                if (f.Uv != null) f.Uv = uv.ToArray();
            }
            keep.Add(f);
        }
        F = keep;
        Compact();
    }

    public void Compact()
    {
        var map = new int[V.Count];
        Array.Fill(map, -1);
        var points = new List<Vector3>(V.Count);
        foreach (var f in F)
            foreach (int i in f.V)
                if (map[i] < 0)
                {
                    map[i] = points.Count;
                    points.Add(V[i]);
                }
        if (points.Count == V.Count) return;
        V = points;
        Remap(map);
    }

    public Vector2 UvAt(FormaFace f, Vector3 p)
    {
        if (f.Uv == null) return Vector2.Zero;
        var o = V[f.V[0]];
        float best = 0;
        int bi = 1, bj = 2;
        int n = f.V.Length;
        for (int i = 1; i + 1 < n; i++)
            for (int j = i + 1; j < n; j += Math.Max(1, n / 8))
            {
                float a = Vector3.Cross(V[f.V[i]] - o, V[f.V[j]] - o).LengthSquared();
                if (a <= best) continue;
                best = a;
                bi = i;
                bj = j;
            }
        if (best <= 0) return f.Uv[0];
        Vector3 u = V[f.V[bi]] - o, w = V[f.V[bj]] - o, q = p - o;
        float uu = Vector3.Dot(u, u), uw = Vector3.Dot(u, w), ww = Vector3.Dot(w, w), qu = Vector3.Dot(q, u), qw = Vector3.Dot(q, w);
        float det = uu * ww - uw * uw;
        if (MathF.Abs(det) < 1e-20f) return f.Uv[0];
        float s = (qu * ww - qw * uw) / det, t = (qw * uu - qu * uw) / det;
        return f.Uv[0] + (f.Uv[bi] - f.Uv[0]) * s + (f.Uv[bj] - f.Uv[0]) * t;
    }

    public void Triangulate(FormaFace f, List<FormaFace> output)
    {
        int n = f.V.Length;
        if (n == 3)
        {
            output.Add(f);
            return;
        }
        var normal = Normal(f);
        var p = new Vector2[n];
        var ax = MathF.Abs(normal.X) > 0.7f ? Vector3.UnitY : Vector3.UnitX;
        var u = Vector3.Normalize(Vector3.Cross(ax, normal.LengthSquared() > 0 ? normal : Vector3.UnitZ));
        var w = Vector3.Cross(normal, u);
        for (int i = 0; i < n; i++) p[i] = new Vector2(Vector3.Dot(V[f.V[i]], u), Vector3.Dot(V[f.V[i]], w));

        var left = new List<int>(n);
        for (int i = 0; i < n; i++) left.Add(i);
        var tris = new List<(int, int, int)>(n - 2);
        bool careful = n <= 96;
        int start = 0;
        while (left.Count > 3)
        {
            int m = left.Count, pick = -1;
            float best = 0;
            for (int s = 0; s < m; s++)
            {
                int k = careful ? s : (start + s) % m;
                int a = left[(k + m - 1) % m], b = left[k], c = left[(k + 1) % m];
                float q = Quality(p[a], p[b], p[c]);
                if (q <= MathF.Max(best, 1e-5f)) continue;
                bool blocked = false;
                for (int t = 0; t < m && !blocked; t++)
                {
                    int o = left[t];
                    if (o == a || o == b || o == c || f.V[o] == f.V[a] || f.V[o] == f.V[b] || f.V[o] == f.V[c]) continue;
                    blocked = InTriangle(p[o], p[a], p[b], p[c]);
                }
                if (blocked) continue;
                best = q;
                pick = k;
                if (!careful && q > 0.05f) break;
            }
            if (pick < 0) break;
            int count = left.Count;
            tris.Add((left[(pick + count - 1) % count], left[pick], left[(pick + 1) % count]));
            left.RemoveAt(pick);
            start = pick + 1;
        }
        if (left.Count == 3 && Quality(p[left[0]], p[left[1]], p[left[2]]) > 1e-6f)
        {
            tris.Add((left[0], left[1], left[2]));
            foreach (var (a, b, c) in tris)
                output.Add(f.Like(new[] { f.V[a], f.V[b], f.V[c] }, f.Uv == null ? null : new[] { f.Uv[a], f.Uv[b], f.Uv[c] }));
            return;
        }

        var center = Center(f);
        var cuv = UvAt(f, center);
        int ci = V.Count;
        V.Add(center);
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            output.Add(f.Like(new[] { f.V[i], f.V[j], ci }, f.Uv == null ? null : new[] { f.Uv[i], f.Uv[j], cuv }));
        }
    }

    static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    static float Quality(Vector2 a, Vector2 b, Vector2 c)
    {
        float area = Cross(b - a, c - a);
        float edge = MathF.Max((b - a).LengthSquared(), MathF.Max((c - b).LengthSquared(), (a - c).LengthSquared()));
        return edge > 0 ? area / edge : 0;
    }

    static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float e = -1e-6f * MathF.Max((b - a).LengthSquared(), (c - a).LengthSquared());
        return Cross(b - a, p - a) >= e && Cross(c - b, p - b) >= e && Cross(a - c, p - c) >= e;
    }

    public FormaMesh Triangulated()
    {
        var m = new FormaMesh { V = new List<Vector3>(V), Crease = new Dictionary<(int, int), float>(Crease) };
        foreach (var f in F)
        {
            int before = m.F.Count;
            m.Triangulate(f, m.F);
            for (int i = before; i < m.F.Count; i++)
                if (ReferenceEquals(m.F[i], f)) m.F[i] = f.Copy();
        }
        return m;
    }

    public void FixTJunctions(float eps)
    {
        for (int pass = 0; pass < 4; pass++)
        {
            var directed = new Dictionary<(int, int), int>();
            foreach (var f in F)
                for (int i = 0; i < f.V.Length; i++)
                {
                    var k = (f.V[i], f.V[(i + 1) % f.V.Length]);
                    directed[k] = directed.GetValueOrDefault(k) + 1;
                }
            var open = new HashSet<(int, int)>();
            var candidates = new HashSet<int>();
            foreach (var (k, c) in directed)
            {
                if (directed.GetValueOrDefault((k.Item2, k.Item1)) == c) continue;
                open.Add(k);
                candidates.Add(k.Item1);
                candidates.Add(k.Item2);
            }
            if (open.Count == 0) return;
            var points = candidates.ToArray();
            Array.Sort(points, (a, b) => V[a].X.CompareTo(V[b].X));
            var xs = new float[points.Length];
            for (int i = 0; i < xs.Length; i++) xs[i] = V[points[i]].X;

            bool changed = false;
            var hits = new List<(float T, int V)>();
            foreach (var f in F)
            {
                List<int>? v = null;
                List<Vector2>? uv = null;
                for (int i = 0; i < f.V.Length; i++)
                {
                    int a = f.V[i], b = f.V[(i + 1) % f.V.Length];
                    hits.Clear();
                    if (open.Contains((a, b)))
                    {
                        Vector3 pa = V[a], d = V[b] - pa;
                        float len = d.Length();
                        float lo = MathF.Min(pa.X, V[b].X) - eps, hi = MathF.Max(pa.X, V[b].X) + eps;
                        int s = Array.BinarySearch(xs, lo);
                        if (s < 0) s = ~s;
                        while (s > 0 && xs[s - 1] >= lo) s--;
                        for (; s < xs.Length && xs[s] <= hi; s++)
                        {
                            int o = points[s];
                            if (o == a || o == b || Array.IndexOf(f.V, o) >= 0) continue;
                            float t = Vector3.Dot(V[o] - pa, d) / (len * len);
                            if (t * len <= eps || (1 - t) * len <= eps) continue;
                            if (Vector3.DistanceSquared(pa + d * t, V[o]) <= eps * eps) hits.Add((t, o));
                        }
                        hits.Sort((x, y) => x.T.CompareTo(y.T));
                    }
                    if (hits.Count > 0 && v == null)
                    {
                        v = new List<int>(f.V.AsSpan(0, i).ToArray());
                        uv = f.Uv == null ? null : new List<Vector2>(f.Uv.AsSpan(0, i).ToArray());
                    }
                    if (v == null) continue;
                    v.Add(a);
                    uv?.Add(f.Uv![i]);
                    foreach (var (t, o) in hits)
                    {
                        v.Add(o);
                        uv?.Add(Vector2.Lerp(f.Uv![i], f.Uv![(i + 1) % f.V.Length], t));
                    }
                }
                if (v == null) continue;
                f.V = v.ToArray();
                f.Uv = uv?.ToArray();
                changed = true;
            }
            if (!changed) return;
        }
    }

    public void FillSlits(float width)
    {
        var count = new Dictionary<(int, int), int>();
        foreach (var f in F)
            for (int i = 0; i < f.V.Length; i++)
            {
                var k = (f.V[i], f.V[(i + 1) % f.V.Length]);
                count[k] = count.GetValueOrDefault(k) + 1;
            }
        var missing = new Dictionary<int, List<int>>();
        foreach (var ((a, b), c) in count)
            for (int k = count.GetValueOrDefault((b, a)); k < c; k++)
            {
                if (!missing.TryGetValue(b, out var list)) missing[b] = list = new();
                list.Add(a);
            }
        foreach (int start in missing.Keys.ToArray())
            while (missing[start].Count > 0)
            {
                var loop = new List<int>();
                int at = start;
                while (missing.TryGetValue(at, out var next) && next.Count > 0 && loop.Count < 16)
                {
                    loop.Add(at);
                    int to = next[^1];
                    next.RemoveAt(next.Count - 1);
                    at = to;
                    int seen = loop.IndexOf(at);
                    if (seen < 0) continue;
                    var ring = loop.GetRange(seen, loop.Count - seen).ToArray();
                    loop.RemoveRange(seen, loop.Count - seen);
                    var face = new FormaFace(ring);
                    float longest = 0;
                    for (int i = 0; i < ring.Length; i++) longest = MathF.Max(longest, Vector3.Distance(V[ring[i]], V[ring[(i + 1) % ring.Length]]));
                    if (ring.Length < 3 || AreaVector(face).Length() * 2f > width * longest) continue;
                    if (F.Count > 0)
                    {
                        var like = F.Find(f => Array.IndexOf(f.V, ring[0]) >= 0 && Array.IndexOf(f.V, ring[1]) >= 0) ?? F[0];
                        face.Color = like.Color;
                        face.Smooth = like.Smooth;
                    }
                    F.Add(face);
                    if (loop.Count == 0) break;
                }
            }
    }

    public void MergeCoplanar()
    {
        var normals = Normals();
        var directed = Directed();
        var region = new int[F.Count];
        Array.Fill(region, -1);
        var groups = new List<List<int>>();
        var queue = new Queue<int>();
        float eps = Tolerance() * 3f;
        for (int s = 0; s < F.Count; s++)
        {
            if (region[s] >= 0) continue;
            var group = new List<int> { s };
            region[s] = groups.Count;
            var n = normals[s];
            float d = Vector3.Dot(n, V[F[s].V[0]]);
            queue.Enqueue(s);
            while (queue.Count > 0)
            {
                int f = queue.Dequeue();
                var v = F[f].V;
                for (int i = 0; i < v.Length; i++)
                {
                    int a = v[i], b = v[(i + 1) % v.Length];
                    if (!directed.TryGetValue((b, a), out int o) || region[o] >= 0 || Crease.ContainsKey(Key(a, b))) continue;
                    var g = F[o];
                    if (!g.Color.Equals(F[s].Color) || g.Smooth != F[s].Smooth || (g.Uv == null) != (F[s].Uv == null)) continue;
                    if (normals[o] != Vector3.Zero && Vector3.Dot(n, normals[o]) < 0.999999f) continue;
                    bool flat = true;
                    foreach (int k in g.V) flat &= MathF.Abs(Vector3.Dot(n, V[k]) - d) <= eps;
                    if (!flat) continue;
                    if (g.Uv != null)
                    {
                        int ia = Array.IndexOf(g.V, a), ib = Array.IndexOf(g.V, b);
                        if (Vector2.DistanceSquared(g.Uv[ia], F[f].Uv![i]) > 1e-6f || Vector2.DistanceSquared(g.Uv[ib], F[f].Uv![(i + 1) % v.Length]) > 1e-6f) continue;
                    }
                    region[o] = groups.Count;
                    group.Add(o);
                    queue.Enqueue(o);
                }
            }
            groups.Add(group);
        }

        var result = new List<FormaFace>();
        foreach (var group in groups)
        {
            if (group.Count == 1)
            {
                result.Add(F[group[0]]);
                continue;
            }
            int id = region[group[0]];
            var next = new Dictionary<int, (int V, Vector2 Uv)>();
            bool simple = true;
            foreach (int f in group)
            {
                var v = F[f].V;
                for (int i = 0; i < v.Length; i++)
                {
                    int a = v[i], b = v[(i + 1) % v.Length];
                    if (directed.TryGetValue((b, a), out int o) && region[o] == id) continue;
                    simple &= next.TryAdd(a, (b, F[f].Uv?[i] ?? Vector2.Zero));
                }
            }
            var loop = new List<int>();
            var uv = new List<Vector2>();
            if (simple && next.Count >= 3)
            {
                int first = next.Keys.First(), at = first;
                do
                {
                    if (!next.TryGetValue(at, out var step)) { simple = false; break; }
                    loop.Add(at);
                    uv.Add(step.Uv);
                    at = step.V;
                } while (at != first && loop.Count <= next.Count);
                simple &= loop.Count == next.Count;
            }
            else simple = false;
            if (simple) result.Add(F[group[0]].Like(loop.ToArray(), F[group[0]].Uv == null ? null : uv.ToArray()));
            else foreach (int f in group) result.Add(F[f]);
        }
        F = result;
        DropCollinear();
        Compact();
    }

    void DropCollinear()
    {
        var uses = new int[V.Count];
        var straight = new int[V.Count];
        foreach (var f in F)
            for (int i = 0; i < f.V.Length; i++)
            {
                int n = f.V.Length, v = f.V[i];
                uses[v]++;
                Vector3 a = V[v] - V[f.V[(i + n - 1) % n]], b = V[f.V[(i + 1) % n]] - V[v];
                float c = Vector3.Cross(a, b).Length();
                if (n > 3 && Vector3.Dot(a, b) > 0 && c <= 1e-5f * a.Length() * b.Length()) straight[v]++;
            }
        foreach (var f in F)
        {
            int n = f.V.Length;
            if (n <= 3) continue;
            var v = new List<int>(n);
            var uv = f.Uv == null ? null : new List<Vector2>(n);
            for (int i = 0; i < n; i++)
            {
                int k = f.V[i];
                if (uses[k] == 2 && straight[k] == 2) continue;
                v.Add(k);
                uv?.Add(f.Uv![i]);
            }
            if (v.Count == n) continue;
            f.V = v.ToArray();
            f.Uv = uv?.ToArray();
        }
        F.RemoveAll(f => f.V.Length < 3);
    }
}
