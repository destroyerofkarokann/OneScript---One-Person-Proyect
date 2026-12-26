using System.Numerics;
using OneScript.Core;
using OneScript.Meshes;
using Raylib_cs;

namespace OneScript.Modeling;

public enum UvMode { Auto, Triplanar, Cylindrical, None }

public sealed record BakeOptions
{
    public float SmoothAngle { get; init; } = 40f;
    public float Occlusion { get; init; } = 0.45f;
    public float Curvature { get; init; } = 0.12f;
    public UvMode Uv { get; init; } = UvMode.Auto;
    public float UvScale { get; init; } = 1f;
    public Color Color { get; init; } = new(200, 200, 200, 255);
}

public sealed class TriangleTree
{
    struct Node
    {
        public Vector3 Min, Max;
        public int Left, Start, Count;
    }

    readonly Vector3[] _p;
    readonly int[] _order;
    readonly List<Node> _nodes = new();

    public TriangleTree(Vector3[] triangles)
    {
        _p = triangles;
        int n = triangles.Length / 3;
        _order = new int[n];
        var centers = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            _order[i] = i;
            centers[i] = (triangles[i * 3] + triangles[i * 3 + 1] + triangles[i * 3 + 2]) / 3f;
        }
        if (n > 0) Build(0, n, centers);
    }

    int Build(int start, int count, Vector3[] centers)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (int i = start; i < start + count; i++)
            for (int k = 0; k < 3; k++)
            {
                min = Vector3.Min(min, _p[_order[i] * 3 + k]);
                max = Vector3.Max(max, _p[_order[i] * 3 + k]);
            }
        int id = _nodes.Count;
        _nodes.Add(new Node { Min = min, Max = max, Start = start, Count = count, Left = -1 });
        if (count <= 4) return id;
        var size = max - min;
        int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        Array.Sort(_order, start, count, Comparer<int>.Create((a, b) => centers[a][axis].CompareTo(centers[b][axis])));
        int half = count / 2;
        Build(start, half, centers);
        int right = Build(start + half, count - half, centers);
        var node = _nodes[id];
        node.Left = right;
        node.Count = 0;
        _nodes[id] = node;
        return id;
    }

    public float Trace(Vector3 origin, Vector3 dir, float max)
    {
        if (_nodes.Count == 0) return max;
        Span<int> stack = stackalloc int[64];
        int top = 0;
        stack[top++] = 0;
        var inv = new Vector3(1f / dir.X, 1f / dir.Y, 1f / dir.Z);
        float best = max;
        while (top > 0)
        {
            int id = stack[--top];
            var node = _nodes[id];
            Vector3 a = (node.Min - origin) * inv, b = (node.Max - origin) * inv;
            Vector3 lo = Vector3.Min(a, b), hi = Vector3.Max(a, b);
            float near = MathF.Max(lo.X, MathF.Max(lo.Y, lo.Z)), far = MathF.Min(hi.X, MathF.Min(hi.Y, hi.Z));
            if (far < 0 || near > far || near > best) continue;
            if (node.Left >= 0)
            {
                stack[top++] = node.Left;
                stack[top++] = id + 1;
                continue;
            }
            for (int i = node.Start; i < node.Start + node.Count; i++)
            {
                int t = _order[i] * 3;
                Vector3 e1 = _p[t + 1] - _p[t], e2 = _p[t + 2] - _p[t], h = Vector3.Cross(dir, e2);
                float det = Vector3.Dot(e1, h);
                if (MathF.Abs(det) < 1e-12f) continue;
                float f = 1f / det;
                var s = origin - _p[t];
                float u = f * Vector3.Dot(s, h);
                if (u < 0 || u > 1) continue;
                var q = Vector3.Cross(s, e1);
                float v = f * Vector3.Dot(dir, q);
                if (v < 0 || u + v > 1) continue;
                float d = f * Vector3.Dot(e2, q);
                if (d > 0 && d < best) best = d;
            }
        }
        return best;
    }
}

public static class FormaBake
{
    const int Rays = 40;

    public static MeshData Bake(FormaMesh source, BakeOptions options)
    {
        if (source.F.Count == 0) throw new ArgumentException("La forma esta vacia");
        source.CheckSize();
        var m = new FormaMesh { V = new List<Vector3>(source.V), Crease = source.Crease };
        var tris = new List<FormaFace>();
        var faceOf = new List<int>();
        for (int f = 0; f < source.F.Count; f++)
        {
            m.Triangulate(source.F[f], tris);
            while (faceOf.Count < tris.Count) faceOf.Add(f);
        }

        var faceNormal = new Vector3[source.F.Count];
        var faceArea = new float[source.F.Count];
        for (int f = 0; f < faceNormal.Length; f++)
        {
            faceNormal[f] = source.Normal(source.F[f]);
            faceArea[f] = source.AreaVector(source.F[f]).Length();
        }
        var incident = new List<int>[m.V.Count];
        for (int f = 0; f < source.F.Count; f++)
            foreach (int v in source.F[f].V)
            {
                var list = incident[v] ??= new List<int>(6);
                if (list.Count == 0 || list[^1] != f) list.Add(f);
            }

        int n = tris.Count * 3;
        var positions = new Vector3[n];
        var normals = new Vector3[n];
        var cos = new Dictionary<float, float>();
        float Cos(float angle)
        {
            if (angle < 0) angle = options.SmoothAngle;
            if (!cos.TryGetValue(angle, out float c)) cos[angle] = c = MathF.Cos(MathF.Max(angle, 0.05f) * MathUtil.Deg2Rad);
            return c;
        }
        for (int t = 0; t < tris.Count; t++)
        {
            int f = faceOf[t];
            float cf = Cos(source.F[f].Smooth);
            for (int k = 0; k < 3; k++)
            {
                int v = tris[t].V[k];
                var sum = Vector3.Zero;
                if (incident[v] is { } around)
                    foreach (int g in around)
                        if (Vector3.Dot(faceNormal[f], faceNormal[g]) >= MathF.Max(cf, Cos(source.F[g].Smooth)) - 1e-5f) sum += faceNormal[g] * faceArea[g];
                positions[t * 3 + k] = m.V[v];
                normals[t * 3 + k] = sum.LengthSquared() > 1e-24f ? Vector3.Normalize(sum) : faceNormal[f];
            }
        }

        var light = Shade(m, source, tris, positions, normals, faceNormal, incident, options);
        var data = new MeshData();
        for (int t = 0; t < tris.Count; t++)
        {
            var color = tris[t].Color ?? options.Color;
            var uv = Uvs(m, tris[t], faceNormal[faceOf[t]], options);
            for (int k = 0; k < 3; k++)
            {
                float l = light[t * 3 + k];
                data.Add(positions[t * 3 + k], normals[t * 3 + k], new Color(Tone(color.R, l), Tone(color.G, l), Tone(color.B, l), color.A), uv[k] * options.UvScale);
            }
        }
        return data;
    }

    static byte Tone(byte c, float light) => (byte)Math.Clamp(light <= 1f ? c * light : c + (255 - c) * (light - 1f), 0, 255);

    static float[] Shade(FormaMesh m, FormaMesh source, List<FormaFace> tris, Vector3[] positions, Vector3[] normals, Vector3[] faceNormal, List<int>[] incident, BakeOptions o)
    {
        int n = positions.Length;
        var light = new float[n];
        Array.Fill(light, 1f);
        if (o.Curvature > 0)
        {
            var directed = source.Directed();
            var bend = new float[m.V.Count];
            var weight = new float[m.V.Count];
            foreach (var ((a, b), f) in directed)
            {
                if (a > b || !directed.TryGetValue((b, a), out int g)) continue;
                var cross = Vector3.Cross(faceNormal[f], faceNormal[g]);
                float s = MathF.Asin(Math.Clamp(cross.Length(), 0, 1)) / (MathF.PI / 2) * MathF.Sign(Vector3.Dot(cross, m.V[b] - m.V[a]));
                float w = Vector3.Distance(m.V[a], m.V[b]);
                bend[a] += s * w;
                bend[b] += s * w;
                weight[a] += w;
                weight[b] += w;
            }
            for (int i = 0; i < n; i++)
            {
                int v = tris[i / 3].V[i % 3];
                if (weight[v] > 0) light[i] += Math.Clamp(bend[v] / weight[v], -1f, 1f) * o.Curvature;
            }
        }
        if (o.Occlusion <= 0) return light;

        var tree = new TriangleTree(positions);
        var (min, max) = source.Bounds();
        float reach = MathF.Max((max - min).Length() * 0.45f, 1e-4f), bias = reach * 2e-3f;
        var unique = new Dictionary<(int, int, int, int), int>();
        var samples = new List<int>();
        var map = new int[n];
        for (int i = 0; i < n; i++)
        {
            var q = normals[i] * 64f;
            var key = (tris[i / 3].V[i % 3], (int)MathF.Round(q.X), (int)MathF.Round(q.Y), (int)MathF.Round(q.Z));
            if (!unique.TryGetValue(key, out int id))
            {
                unique[key] = id = samples.Count;
                samples.Add(i);
            }
            map[i] = id;
        }
        var ao = new float[samples.Count];
        Parallel.For(0, samples.Count, s =>
        {
            int i = samples[s], t = i / 3 * 3;
            var normal = normals[i];
            var center = (positions[t] + positions[t + 1] + positions[t + 2]) / 3f;
            var origin = positions[i] + normal * bias + (center - positions[i]) * 0.02f;
            var side = Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX, normal));
            var up = Vector3.Cross(normal, side);
            float sum = 0;
            for (int r = 0; r < Rays; r++)
            {
                float u = (r + 0.5f) / Rays, a = r * 2.39996323f;
                float radius = MathF.Sqrt(u);
                var dir = side * (MathF.Cos(a) * radius) + up * (MathF.Sin(a) * radius) + normal * MathF.Sqrt(1 - u);
                float d = tree.Trace(origin, dir, reach);
                float open = d / reach;
                sum += open * (2f - open);
            }
            ao[s] = sum / Rays;
        });
        for (int i = 0; i < n; i++) light[i] *= 1f - o.Occlusion * (1f - ao[map[i]]);
        return light;
    }

    static Vector2[] Uvs(FormaMesh m, FormaFace f, Vector3 n, BakeOptions o)
    {
        if (o.Uv == UvMode.None) return new Vector2[3];
        if (o.Uv == UvMode.Auto && f.Uv != null) return f.Uv;
        var uv = new Vector2[3];
        if (o.Uv == UvMode.Cylindrical && MathF.Abs(n.Y) < 0.9f)
        {
            float first = 0;
            for (int i = 0; i < 3; i++)
            {
                var p = m.V[f.V[i]];
                float a = p.X * p.X + p.Z * p.Z < 1e-10f ? float.NaN : MathF.Atan2(p.Z, p.X) / MathF.Tau;
                if (i == 0 || float.IsNaN(first)) first = a;
                else if (a - first > 0.5f) a -= 1f;
                else if (a - first < -0.5f) a += 1f;
                uv[i] = new Vector2(a, p.Y);
            }
            float sum = 0;
            int known = 0;
            foreach (var q in uv)
                if (!float.IsNaN(q.X))
                {
                    sum += q.X;
                    known++;
                }
            for (int i = 0; i < 3; i++)
                if (float.IsNaN(uv[i].X)) uv[i].X = known > 0 ? sum / known : 0;
            return uv;
        }
        var abs = Vector3.Abs(n);
        for (int i = 0; i < 3; i++)
        {
            var p = m.V[f.V[i]];
            uv[i] = abs.Y >= abs.X && abs.Y >= abs.Z ? new Vector2(p.X * MathF.Sign(n.Y), p.Z)
                : abs.X >= abs.Z ? new Vector2(-p.Z * MathF.Sign(n.X), p.Y)
                : new Vector2(p.X * MathF.Sign(n.Z), p.Y);
        }
        return uv;
    }
}
