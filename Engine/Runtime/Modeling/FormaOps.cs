using System.Numerics;
using OneScript.Core;

namespace OneScript.Modeling;

public static class FormaOps
{
    public static FormaMesh Mirror(FormaMesh source, int axis, bool keepPositive = true)
    {
        var m = source.Triangulated();
        float eps = m.Tolerance(), sign = keepPositive ? 1f : -1f;
        var output = new FormaMesh { V = m.V, Crease = m.Crease };
        var cuts = new Dictionary<(int, int), int>();
        for (int i = 0; i < m.V.Count; i++)
        {
            var p = m.V[i];
            if (MathF.Abs(p[axis]) > eps) continue;
            p[axis] = 0;
            m.V[i] = p;
        }

        int Cut(int a, int b)
        {
            var key = FormaMesh.Key(a, b);
            if (cuts.TryGetValue(key, out int id)) return id;
            Vector3 p = m.V[key.Item1], q = m.V[key.Item2];
            var c = Vector3.Lerp(p, q, p[axis] / (p[axis] - q[axis]));
            c[axis] = 0;
            cuts[key] = id = m.V.Count;
            m.V.Add(c);
            return id;
        }

        foreach (var f in m.F)
        {
            bool any = false;
            foreach (int i in f.V) any |= m.V[i][axis] * sign > 0;
            if (!any) continue;
            var v = new List<int>(4);
            var uv = f.Uv == null ? null : new List<Vector2>(4);
            for (int i = 0; i < f.V.Length; i++)
            {
                int j = (i + 1) % f.V.Length;
                float a = m.V[f.V[i]][axis] * sign, b = m.V[f.V[j]][axis] * sign;
                if (a >= 0)
                {
                    v.Add(f.V[i]);
                    uv?.Add(f.Uv![i]);
                }
                if (a * b >= 0) continue;
                int c = Cut(f.V[i], f.V[j]);
                v.Add(c);
                uv?.Add(Vector2.Lerp(f.Uv![i], f.Uv![j], a / (a - b)));
            }
            if (v.Count >= 3) output.F.Add(f.Like(v.ToArray(), uv?.ToArray()));
        }
        if (output.F.Count == 0) throw new ArgumentException($"mirror: no hay geometria en el lado {(keepPositive ? "positivo" : "negativo")} del eje {"xyz"[axis]}");
        output.Clean();
        var copy = output.Clone();
        var flip = Vector3.One;
        flip[axis] = -1;
        copy.Transform(Matrix4x4.CreateScale(flip));
        output.Append(copy);
        output.Weld(eps);
        output.MergeCoplanar();
        output.CheckSize();
        return output;
    }

    static List<List<int>> Regions(FormaMesh m, HashSet<int> selected, Dictionary<(int, int), int> directed)
    {
        var regions = new List<List<int>>();
        var seen = new HashSet<int>();
        var queue = new Queue<int>();
        foreach (int s in selected.OrderBy(i => i))
        {
            if (!seen.Add(s)) continue;
            var region = new List<int>();
            queue.Enqueue(s);
            while (queue.Count > 0)
            {
                int f = queue.Dequeue();
                region.Add(f);
                var v = m.F[f].V;
                for (int i = 0; i < v.Length; i++)
                    if (directed.TryGetValue((v[(i + 1) % v.Length], v[i]), out int o) && selected.Contains(o) && seen.Add(o)) queue.Enqueue(o);
            }
            regions.Add(region);
        }
        return regions;
    }

    static Vector3 Solve(List<(Vector3 N, float D)> planes)
    {
        var kept = new List<(Vector3 N, float D)>();
        foreach (var p in planes)
        {
            if (p.N == Vector3.Zero) continue;
            bool dup = false;
            foreach (var k in kept) dup |= Vector3.Dot(k.N, p.N) > 0.9995f;
            if (!dup) kept.Add(p);
        }
        if (kept.Count == 0) return Vector3.Zero;
        if (kept.Count == 1) return kept[0].N * kept[0].D;
        var a = new Matrix4x4();
        var r = Vector3.Zero;
        float max = 0;
        foreach (var (n, d) in kept)
        {
            a.M11 += n.X * n.X; a.M12 += n.X * n.Y; a.M13 += n.X * n.Z;
            a.M22 += n.Y * n.Y; a.M23 += n.Y * n.Z; a.M33 += n.Z * n.Z;
            r += n * d;
            max = MathF.Max(max, MathF.Abs(d));
        }
        a.M21 = a.M12; a.M31 = a.M13; a.M32 = a.M23;
        a.M11 += 1e-4f; a.M22 += 1e-4f; a.M33 += 1e-4f; a.M44 = 1;
        if (!Matrix4x4.Invert(a, out var inv)) return kept[0].N * kept[0].D;
        var x = Vector3.Transform(r, inv);
        float len = x.Length();
        return len > max * 3f ? x * (max * 3f / len) : x;
    }

    static FormaMesh Lift(FormaMesh m, HashSet<int> selected, Func<List<int>, Dictionary<int, Vector3>, Dictionary<(int, int), int>, Dictionary<int, Vector3>> move)
    {
        var directed = m.Directed();
        var result = new FormaMesh { V = new List<Vector3>(m.V), Crease = new Dictionary<(int, int), float>(m.Crease) };
        for (int f = 0; f < m.F.Count; f++)
            if (!selected.Contains(f)) result.F.Add(m.F[f].Copy());
        foreach (var region in Regions(m, selected, directed))
        {
            var inside = region.ToHashSet();
            var boundary = new Dictionary<(int, int), int>();
            var points = new Dictionary<int, Vector3>();
            foreach (int f in region)
            {
                var v = m.F[f].V;
                for (int i = 0; i < v.Length; i++)
                {
                    int a = v[i], b = v[(i + 1) % v.Length];
                    points[a] = m.V[a];
                    if (!directed.TryGetValue((b, a), out int o) || !inside.Contains(o)) boundary[(a, b)] = f;
                }
            }
            var moved = move(region, points, boundary);
            var ids = new Dictionary<int, int>(moved.Count);
            foreach (var (i, p) in moved)
            {
                ids[i] = result.V.Count;
                result.V.Add(p);
            }
            foreach (int f in region)
            {
                var face = m.F[f].Copy();
                for (int i = 0; i < face.V.Length; i++) face.V[i] = ids[face.V[i]];
                result.F.Add(face);
            }
            foreach (var ((a, b), f) in boundary) result.F.Add(m.F[f].Like(new[] { a, b, ids[b], ids[a] }));
        }
        result.Clean();
        result.CheckSize();
        return result;
    }

    public static FormaMesh Extrude(FormaMesh m, HashSet<int> selected, float amount, float scale = 1f)
    {
        if (amount == 0) throw new ArgumentException("extrude necesita una distancia distinta de 0");
        var normals = m.Normals();
        return Lift(m, selected, (region, points, _) =>
        {
            var planes = new Dictionary<int, List<(Vector3, float)>>();
            var center = Vector3.Zero;
            foreach (int f in region)
                foreach (int v in m.F[f].V)
                {
                    if (!planes.TryGetValue(v, out var list)) planes[v] = list = new();
                    list.Add((normals[f], amount));
                }
            foreach (var p in points.Values) center += p;
            center /= points.Count;
            var moved = new Dictionary<int, Vector3>(points.Count);
            foreach (var (i, p) in points) moved[i] = center + (p - center) * scale + Solve(planes[i]);
            return moved;
        });
    }

    public static FormaMesh Inset(FormaMesh m, HashSet<int> selected, float amount, float depth = 0f)
    {
        if (amount <= 0) throw new ArgumentException("inset necesita una distancia mayor que 0");
        var normals = m.Normals();
        return Lift(m, selected, (region, points, boundary) =>
        {
            var inward = new Dictionary<int, Vector3>();
            var second = new Dictionary<int, Vector3>();
            var up = new Dictionary<int, Vector3>();
            foreach (int f in region)
                foreach (int v in m.F[f].V) up[v] = up.GetValueOrDefault(v) + normals[f];
            foreach (var ((a, b), f) in boundary)
            {
                var side = Vector3.Normalize(Vector3.Cross(normals[f], m.V[b] - m.V[a]));
                foreach (int v in new[] { a, b })
                    if (!inward.TryAdd(v, side)) second[v] = side;
            }
            var moved = new Dictionary<int, Vector3>(points.Count);
            foreach (var (i, p) in points)
            {
                var offset = up[i].LengthSquared() > 0 ? Vector3.Normalize(up[i]) * depth : Vector3.Zero;
                if (inward.TryGetValue(i, out var n1))
                {
                    var n2 = second.GetValueOrDefault(i, n1);
                    offset += (n1 + n2) * (amount / MathF.Max(1f + Vector3.Dot(n1, n2), 0.15f));
                }
                moved[i] = p + offset;
            }
            foreach (int f in region)
            {
                var v = m.F[f].V;
                var area = Vector3.Zero;
                for (int i = 1; i + 1 < v.Length; i++) area += Vector3.Cross(moved[v[i]] - moved[v[0]], moved[v[i + 1]] - moved[v[0]]);
                bool bad = Vector3.Dot(area, normals[f]) <= 0;
                for (int i = 0; i < v.Length && !bad; i++)
                {
                    int j = (i + 1) % v.Length;
                    bad = boundary.ContainsKey((v[i], v[j])) && Vector3.Dot(moved[v[j]] - moved[v[i]], m.V[v[j]] - m.V[v[i]]) <= 0;
                }
                if (bad) throw new ArgumentException($"inset de {amount} es demasiado grande para la cara seleccionada");
            }
            return moved;
        });
    }

    public static FormaMesh Shell(FormaMesh source, float inner, float outer, string? open)
    {
        if (inner < 0 || outer < 0 || inner + outer <= 0) throw new ArgumentException("shell necesita un grosor mayor que 0");
        var m = source.Clone();
        m.MergeCoplanar();
        if (m.OpenEdges() > 0) throw new ArgumentException("shell necesita una malla cerrada");
        var normals = m.Normals();
        var opened = open == null ? new HashSet<int>() : FormaSelect.Faces(m, open);
        if (opened.Count == m.F.Count) throw new ArgumentException("shell: 'open' no puede quitar todas las caras");

        var planes = new List<(int Face, Vector3 N)>[m.V.Count];
        for (int f = 0; f < m.F.Count; f++)
            foreach (int v in m.F[f].V) (planes[v] ??= new()).Add((f, normals[f]));

        List<Vector3> Offset(float d)
        {
            var points = new List<Vector3>(m.V.Count);
            var list = new List<(Vector3, float)>();
            for (int i = 0; i < m.V.Count; i++)
            {
                list.Clear();
                foreach (var (f, n) in planes[i]) list.Add((n, opened.Contains(f) ? 0f : d));
                points.Add(m.V[i] + (d == 0 ? Vector3.Zero : Solve(list)));
            }
            return points;
        }

        var result = new FormaMesh { V = Offset(outer) };
        int offset = m.V.Count;
        result.V.AddRange(Offset(-inner));
        var directed = m.Directed();
        for (int f = 0; f < m.F.Count; f++)
        {
            if (opened.Contains(f)) continue;
            var face = m.F[f];
            result.F.Add(face.Copy());
            var back = face.Copy();
            for (int i = 0; i < back.V.Length; i++) back.V[i] += offset;
            back.Flip();
            result.F.Add(back);
            for (int i = 0; i < face.V.Length; i++)
            {
                int a = face.V[i], b = face.V[(i + 1) % face.V.Length];
                if (opened.Contains(directed[(b, a)])) result.F.Add(face.Like(new[] { b, a, a + offset, b + offset }));
            }
        }
        result.Clean();
        result.CheckSize();
        return result;
    }

    public static FormaMesh Bevel(FormaMesh source, HashSet<(int, int)> edges, float width, int segments, out float used)
    {
        if (width <= 0) throw new ArgumentException("bevel necesita un ancho mayor que 0");
        segments = Math.Clamp(segments, 1, 3);
        var m = source;
        used = width;
        for (int k = 0; k < segments; k++)
        {
            float a = MathF.PI / 4 / (1 << k), d = segments == 1 ? used : used * (MathF.Tan(a) - MathF.Tan(a / 2));
            m = Chamfer(m, edges, d, out float real, out edges);
            if (k == 0) used *= real / d;
            if (edges.Count == 0) break;
        }
        m.Clean();
        m.CheckSize();
        return m;
    }

    struct Corner
    {
        public int Face, Index, In, Out;
    }

    static List<Corner>? Fan(FormaMesh m, Dictionary<(int, int), int> directed, List<(int Face, int Index)> uses, int v)
    {
        var fan = new List<Corner>(uses.Count);
        var (f, i) = uses[0];
        int first = f;
        do
        {
            var fv = m.F[f].V;
            int n = fv.Length;
            var c = new Corner { Face = f, Index = i, In = fv[(i + n - 1) % n], Out = fv[(i + 1) % n] };
            fan.Add(c);
            if (fan.Count > uses.Count || !directed.TryGetValue((c.Out, v), out f)) return null;
            i = Array.IndexOf(m.F[f].V, v);
        } while (f != first);
        return fan.Count == uses.Count ? fan : null;
    }

    static FormaMesh Chamfer(FormaMesh m, HashSet<(int, int)> selected, float width, out float used, out HashSet<(int, int)> strips)
    {
        var directed = m.Directed();
        var normals = m.Normals();
        var edges = new HashSet<(int, int)>();
        foreach (var (a, b) in selected)
            if (directed.ContainsKey((a, b)) && directed.ContainsKey((b, a))) edges.Add((a, b));

        var uses = new List<(int, int)>[m.V.Count];
        for (int f = 0; f < m.F.Count; f++)
            for (int i = 0; i < m.F[f].V.Length; i++) (uses[m.F[f].V[i]] ??= new()).Add((f, i));
        var fans = new Dictionary<int, List<Corner>>();
        foreach (var e in edges.ToArray())
            foreach (int v in new[] { e.Item1, e.Item2 })
            {
                if (fans.ContainsKey(v)) continue;
                if (Fan(m, directed, uses[v], v) is { } fan) fans[v] = fan;
                else edges.RemoveWhere(x => x.Item1 == v || x.Item2 == v);
            }
        if (edges.Count == 0) throw new ArgumentException("bevel: las aristas seleccionadas no son manifold");

        bool Beveled(int a, int b) => edges.Contains(FormaMesh.Key(a, b));

        var moves = new List<Vector3>();
        var origin = new List<int>();
        var corner = new Dictionary<(int, int), int[]>();
        var caps = new List<(int[] Ring, int Face)>();

        int Point(int v, Vector3 move)
        {
            moves.Add(move);
            origin.Add(v);
            return m.V.Count + moves.Count - 1;
        }

        foreach (var (v, fan) in fans)
        {
            int n = fan.Count;
            var separators = new List<int>();
            bool touched = false;
            for (int i = 0; i < n; i++)
            {
                bool bevel = Beveled(v, fan[i].Out);
                touched |= bevel;
                if (bevel || Vector3.Dot(normals[fan[i].Face], normals[fan[(i + 1) % n].Face]) < 0.9999f) separators.Add(i);
            }
            if (!touched || separators.Count < 2) continue;

            int count = separators.Count;
            var sectors = new (int From, int Length, int A, int B, bool BevelA, bool BevelB, Vector3 InA, Vector3 InB)[count];
            for (int s = 0; s < count; s++)
            {
                int from = (separators[s] + 1) % n, to = separators[(s + 1) % count];
                int length = (to - from + n) % n + 1;
                int a = fan[from].In, b = fan[to].Out;
                var normal = Vector3.Zero;
                for (int i = 0; i < length; i++) normal += m.AreaVector(m.F[fan[(from + i) % n].Face]);
                normal = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : normals[fan[from].Face];
                sectors[s] = (from, length, a, b, Beveled(v, a), Beveled(v, b),
                    Vector3.Normalize(Vector3.Cross(normal, m.V[v] - m.V[a])), Vector3.Normalize(Vector3.Cross(normal, m.V[b] - m.V[v])));
            }

            var slide = new int[count];
            for (int s = 0; s < count; s++)
            {
                var sec = sectors[s];
                var next = sectors[(s + 1) % count];
                slide[s] = -1;
                if (sec.BevelB) continue;
                var dir = Vector3.Normalize(m.V[sec.B] - m.V[v]);
                float t = 0;
                if (sec.BevelA) t = Along(dir, sec.InA);
                if (next.BevelB) t = MathF.Max(t, Along(dir, next.InB));
                if (t > 0) slide[s] = Point(v, dir * t);
            }

            var ring = new List<int>();
            for (int s = 0; s < count; s++)
            {
                var sec = sectors[s];
                int before = slide[(s + count - 1) % count], after = slide[s];
                int[] pts;
                if (sec.BevelA && sec.BevelB)
                    pts = new[] { Point(v, (sec.InA + sec.InB) / MathF.Max(1f + Vector3.Dot(sec.InA, sec.InB), 0.1f)) };
                else if (sec.BevelA) pts = new[] { after };
                else if (sec.BevelB) pts = new[] { before };
                else
                {
                    int p = before < 0 ? v : before, q = after < 0 ? v : after;
                    pts = p == q ? new[] { p } : new[] { p, q };
                }
                for (int i = 0; i < sec.Length; i++)
                {
                    var c = fan[(sec.From + i) % n];
                    corner[(c.Face, c.Index)] = i == 0 ? pts : new[] { pts[^1] };
                }
                ring.AddRange(pts);
            }
            ring.Reverse();
            var clean = new List<int>();
            foreach (int p in ring)
                if (clean.Count == 0 || clean[^1] != p) clean.Add(p);
            while (clean.Count > 1 && clean[0] == clean[^1]) clean.RemoveAt(clean.Count - 1);
            if (clean.Count >= 3) caps.Add((clean.ToArray(), fan[0].Face));
        }

        Vector3 Move(int id) => id < m.V.Count ? Vector3.Zero : moves[id - m.V.Count];
        float limit = width;
        for (int f = 0; f < m.F.Count; f++)
        {
            var v = m.F[f].V;
            for (int i = 0; i < v.Length; i++)
            {
                int j = (i + 1) % v.Length;
                corner.TryGetValue((f, i), out var pi);
                corner.TryGetValue((f, j), out var pj);
                if (pi == null && pj == null) continue;
                var d = m.V[v[j]] - m.V[v[i]];
                float len = d.Length();
                if (len <= 0) continue;
                float shrink = (pi == null ? 0 : Vector3.Dot(Move(pi[^1]), d)) - (pj == null ? 0 : Vector3.Dot(Move(pj[0]), d));
                if (shrink > 0) limit = MathF.Min(limit, 0.96f * len * len / shrink);
            }
        }
        used = limit;

        var result = new FormaMesh { V = new List<Vector3>(m.V), Crease = new Dictionary<(int, int), float>(m.Crease) };
        for (int i = 0; i < moves.Count; i++) result.V.Add(m.V[origin[i]] + moves[i] * used);

        for (int f = 0; f < m.F.Count; f++)
        {
            var face = m.F[f];
            var v = new List<int>(face.V.Length + 4);
            var uv = face.Uv == null ? null : new List<Vector2>(face.V.Length + 4);
            for (int i = 0; i < face.V.Length; i++)
            {
                if (!corner.TryGetValue((f, i), out var pts))
                {
                    v.Add(face.V[i]);
                    uv?.Add(face.Uv![i]);
                    continue;
                }
                foreach (int p in pts)
                {
                    v.Add(p);
                    uv?.Add(m.UvAt(face, result.V[p]));
                }
            }
            result.F.Add(face.Like(v.ToArray(), uv?.ToArray()));
        }

        strips = new HashSet<(int, int)>();
        foreach (var (a, b) in edges)
        {
            int f = directed[(a, b)], g = directed[(b, a)];
            int[] fv = m.F[f].V, gv = m.F[g].V;
            int fa = EdgeStart(fv, a, b), gb = EdgeStart(gv, b, a);
            int la = Last(f, fa, a), lb = First(f, (fa + 1) % fv.Length, b), rb = Last(g, gb, b), ra = First(g, (gb + 1) % gv.Length, a);
            result.F.Add(m.F[f].Like(new[] { lb, la, ra, rb }));
            if (la != lb) strips.Add(FormaMesh.Key(la, lb));
            if (ra != rb) strips.Add(FormaMesh.Key(ra, rb));
        }
        foreach (var (ring, f) in caps) result.F.Add(m.F[f].Like(ring));
        result.F.RemoveAll(face => Degenerate(face.V));
        strips.RemoveWhere(e => e.Item1 == e.Item2);
        return result;

        int Last(int f, int i, int v) => corner.TryGetValue((f, i), out var p) ? p[^1] : v;
        int First(int f, int i, int v) => corner.TryGetValue((f, i), out var p) ? p[0] : v;
    }

    static bool Degenerate(int[] v)
    {
        int distinct = 0;
        for (int i = 0; i < v.Length; i++)
            if (v[i] != v[(i + 1) % v.Length]) distinct++;
        return distinct < 3;
    }

    static int EdgeStart(int[] v, int a, int b)
    {
        for (int i = 0; i < v.Length; i++)
            if (v[i] == a && v[(i + 1) % v.Length] == b) return i;
        return 0;
    }

    static float Along(Vector3 dir, Vector3 inward)
    {
        float d = Vector3.Dot(dir, inward);
        return d > 0.1f ? 1f / d : 1f;
    }

    public static FormaMesh Subdivide(FormaMesh source, int levels, float creaseAngle)
    {
        levels = Math.Clamp(levels, 1, 5);
        var m = source.Clone();
        if (creaseAngle > 0)
        {
            var directed = m.Directed();
            var normals = m.Normals();
            float cos = MathF.Cos(creaseAngle * MathUtil.Deg2Rad);
            foreach (var ((a, b), f) in directed)
                if (a < b && directed.TryGetValue((b, a), out int g) && Vector3.Dot(normals[f], normals[g]) < cos) m.Crease[(a, b)] = 100f;
        }
        for (int i = 0; i < levels; i++)
        {
            int corners = 0;
            foreach (var f in m.F) corners += f.V.Length;
            m.CheckSize(corners * 2);
            m = CatmullClark(m);
        }
        return m;
    }

    static FormaMesh CatmullClark(FormaMesh m)
    {
        int nv = m.V.Count, nf = m.F.Count;
        var edgeId = new Dictionary<(int, int), int>();
        var ends = new List<(int A, int B)>();
        var edgeFaces = new List<(int F, int G, int Count)>();
        foreach (var (f, fi) in m.F.Select((f, i) => (f, i)))
            for (int i = 0; i < f.V.Length; i++)
            {
                var k = FormaMesh.Key(f.V[i], f.V[(i + 1) % f.V.Length]);
                if (edgeId.TryGetValue(k, out int e))
                {
                    var x = edgeFaces[e];
                    edgeFaces[e] = (x.F, fi, x.Count + 1);
                    continue;
                }
                edgeId[k] = ends.Count;
                ends.Add(k);
                edgeFaces.Add((fi, -1, 1));
            }

        var center = new Vector3[nf];
        for (int f = 0; f < nf; f++) center[f] = m.Center(m.F[f]);
        var edgePoint = new Vector3[ends.Count];
        var sharpness = new float[ends.Count];
        var faceSum = new Vector3[nv];
        var faceCount = new int[nv];
        var midSum = new Vector3[nv];
        var edgeCount = new int[nv];
        var sharpSum = new Vector3[nv];
        var sharpCount = new int[nv];
        var sharpMin = new float[nv];
        Array.Fill(sharpMin, float.MaxValue);
        for (int f = 0; f < nf; f++)
            foreach (int v in m.F[f].V)
            {
                faceSum[v] += center[f];
                faceCount[v]++;
            }
        for (int e = 0; e < ends.Count; e++)
        {
            var (a, b) = ends[e];
            var mid = (m.V[a] + m.V[b]) * 0.5f;
            float s = edgeFaces[e].Count == 2 ? m.Crease.GetValueOrDefault((a, b)) : 100f;
            sharpness[e] = s;
            var smooth = s < 1f ? (mid * 2 + center[edgeFaces[e].F] + center[edgeFaces[e].G]) * 0.25f : mid;
            edgePoint[e] = s <= 0 ? smooth : Vector3.Lerp(smooth, mid, MathF.Min(s, 1f));
            foreach (var (v, o) in new[] { (a, b), (b, a) })
            {
                midSum[v] += mid;
                edgeCount[v]++;
                if (s <= 0) continue;
                sharpSum[v] += m.V[o];
                sharpCount[v]++;
                sharpMin[v] = MathF.Min(sharpMin[v], s);
            }
        }

        var r = new FormaMesh();
        for (int v = 0; v < nv; v++)
        {
            var p = m.V[v];
            if (faceCount[v] == 0)
            {
                r.V.Add(p);
                continue;
            }
            float n = edgeCount[v];
            var smooth = (faceSum[v] / faceCount[v] + midSum[v] / n * 2f + p * (n - 3f)) / n;
            if (sharpCount[v] >= 2)
            {
                var hard = sharpCount[v] == 2 ? (sharpSum[v] + p * 6f) / 8f : p;
                smooth = Vector3.Lerp(smooth, hard, MathF.Min(sharpMin[v], 1f));
            }
            r.V.Add(smooth);
        }
        r.V.AddRange(edgePoint);
        r.V.AddRange(center);
        for (int e = 0; e < ends.Count; e++)
        {
            if (edgeFaces[e].Count != 2 || sharpness[e] <= 1f) continue;
            r.Crease[(ends[e].A, nv + e)] = sharpness[e] - 1f;
            r.Crease[(ends[e].B, nv + e)] = sharpness[e] - 1f;
        }
        for (int f = 0; f < nf; f++)
        {
            var face = m.F[f];
            int n = face.V.Length;
            var cuv = Vector2.Zero;
            if (face.Uv != null)
            {
                foreach (var u in face.Uv) cuv += u;
                cuv /= n;
            }
            for (int i = 0; i < n; i++)
            {
                int before = face.V[(i + n - 1) % n], at = face.V[i], after = face.V[(i + 1) % n];
                var ids = new[] { at, nv + edgeId[FormaMesh.Key(at, after)], nv + ends.Count + f, nv + edgeId[FormaMesh.Key(before, at)] };
                r.F.Add(face.Like(ids, face.Uv == null ? null : new[]
                {
                    face.Uv[i], (face.Uv[i] + face.Uv[(i + 1) % n]) * 0.5f, cuv, (face.Uv[(i + n - 1) % n] + face.Uv[i]) * 0.5f
                }));
            }
        }
        return r;
    }
}
