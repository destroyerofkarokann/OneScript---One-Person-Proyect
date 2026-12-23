using System.Numerics;
using Raylib_cs;

namespace OneScript.Graphics;

public static class OutlineMesh
{
    public static unsafe Mesh[] Build(Model model)
    {
        var list = new List<Mesh>(model.MeshCount);
        for (int i = 0; i < model.MeshCount; i++)
            if (TryBuild(model.Meshes[i], out var m)) list.Add(m);
        return list.ToArray();
    }

    public static unsafe bool TryBuild(Mesh src, out Mesh result)
    {
        result = default;
        if (src.Vertices == null || src.VertexCount <= 0) return false;
        int n = src.VertexCount;
        var positions = (Vector3*)src.Vertices;

        var sums = new Dictionary<(int, int, int), Vector3>(n);
        var keys = new (int, int, int)[n];
        for (int v = 0; v < n; v++) keys[v] = Key(positions[v]);

        if (src.Normals != null)
        {
            var normals = (Vector3*)src.Normals;
            for (int v = 0; v < n; v++) sums[keys[v]] = sums.GetValueOrDefault(keys[v]) + normals[v];
        }
        else
        {
            int tris = src.TriangleCount;
            for (int t = 0; t < tris; t++)
            {
                int a, b, c;
                if (src.Indices != null) { a = src.Indices[t * 3]; b = src.Indices[t * 3 + 1]; c = src.Indices[t * 3 + 2]; }
                else { a = t * 3; b = t * 3 + 1; c = t * 3 + 2; }
                if (c >= n) break;
                var fn = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
                sums[keys[a]] = sums.GetValueOrDefault(keys[a]) + fn;
                sums[keys[b]] = sums.GetValueOrDefault(keys[b]) + fn;
                sums[keys[c]] = sums.GetValueOrDefault(keys[c]) + fn;
            }
        }

        var mesh = new Mesh { VertexCount = n, TriangleCount = src.TriangleCount };
        mesh.Vertices = (float*)Raylib.MemAlloc((uint)(n * 3 * sizeof(float)));
        mesh.Normals = (float*)Raylib.MemAlloc((uint)(n * 3 * sizeof(float)));
        mesh.TexCoords = (float*)Raylib.MemAlloc((uint)(n * 2 * sizeof(float)));
        Buffer.MemoryCopy(src.Vertices, mesh.Vertices, n * 3 * sizeof(float), n * 3 * sizeof(float));
        for (int v = 0; v < n; v++)
        {
            var s = sums.GetValueOrDefault(keys[v]);
            ((Vector3*)mesh.Normals)[v] = s.LengthSquared() > 1e-12f ? Vector3.Normalize(s) : Vector3.Zero;
            ((Vector2*)mesh.TexCoords)[v] = Vector2.Zero;
        }
        if (src.Indices != null)
        {
            int count = src.TriangleCount * 3;
            mesh.Indices = (ushort*)Raylib.MemAlloc((uint)(count * sizeof(ushort)));
            Buffer.MemoryCopy(src.Indices, mesh.Indices, count * sizeof(ushort), count * sizeof(ushort));
        }
        Raylib.UploadMesh(ref mesh, false);
        result = mesh;
        return true;
    }

    static (int, int, int) Key(Vector3 p) =>
        ((int)MathF.Round(p.X * 10000), (int)MathF.Round(p.Y * 10000), (int)MathF.Round(p.Z * 10000));

    public static void Unload(Mesh[]? meshes)
    {
        if (meshes == null) return;
        foreach (var m in meshes) Raylib.UnloadMesh(m);
    }
}
