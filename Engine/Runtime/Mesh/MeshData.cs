using System.Numerics;
using Raylib_cs;

namespace OneScript.Meshes;

public sealed class MeshData
{
    public readonly List<Vector3> Positions = new();
    public readonly List<Vector3> Normals = new();
    public readonly List<Color> Colors = new();
    public readonly List<Vector2> Uvs = new();

    public int VertexCount => Positions.Count;
    public int TriangleCount => Positions.Count / 3;

    public bool HasTransparency
    {
        get
        {
            foreach (var c in Colors)
                if (c.A < 255) return true;
            return false;
        }
    }

    public BoundingBox Bounds
    {
        get
        {
            if (Positions.Count == 0) return new BoundingBox(Vector3.Zero, Vector3.Zero);
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var p in Positions)
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            return new BoundingBox(min, max);
        }
    }

    public void Add(Vector3 p, Vector3 n, Color c, Vector2 uv = default)
    {
        Uvs.Add(uv);
        Positions.Add(p);
        Normals.Add(n);
        Colors.Add(c);
    }

    public unsafe Raylib_cs.Mesh ToMesh()
    {
        int n = Positions.Count;
        if (n == 0 || n > 65535 * 3) throw new InvalidOperationException("Malla vacia o demasiado grande");
        var mesh = new Raylib_cs.Mesh { VertexCount = n, TriangleCount = n / 3 };
        mesh.Vertices = (float*)Raylib.MemAlloc((uint)(n * 3 * sizeof(float)));
        mesh.Normals = (float*)Raylib.MemAlloc((uint)(n * 3 * sizeof(float)));
        mesh.TexCoords = (float*)Raylib.MemAlloc((uint)(n * 2 * sizeof(float)));
        mesh.Colors = (byte*)Raylib.MemAlloc((uint)(n * 4));
        for (int i = 0; i < n; i++)
        {
            ((Vector3*)mesh.Vertices)[i] = Positions[i];
            ((Vector3*)mesh.Normals)[i] = Normals[i];
            ((Vector2*)mesh.TexCoords)[i] = Uvs[i];
            ((Color*)mesh.Colors)[i] = Colors[i];
        }
        Raylib.UploadMesh(ref mesh, false);
        return mesh;
    }

    public Model ToModel() => Raylib.LoadModelFromMesh(ToMesh());
}
