using System.Numerics;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

namespace OneScript.Meshes;

public static class GltfExporter
{
    const int MaxPrimitive = 65_532;

    public static void Export(MeshData data, string path, string name = "mesh")
    {
        if (data.TriangleCount == 0) throw new InvalidOperationException("No hay triangulos para exportar");
        var alpha = data.HasTransparency ? AlphaMode.BLEND : AlphaMode.OPAQUE;

        var mesh = new MeshBuilder<VertexPositionNormal, VertexColor1Texture1>(name);
        for (int start = 0; start < data.VertexCount; start += MaxPrimitive)
        {
            var prim = mesh.UsePrimitive(Matte(start == 0 ? name + "_mat" : $"{name}_mat{start / MaxPrimitive}", alpha));
            int end = Math.Min(start + MaxPrimitive, data.VertexCount);
            for (int i = start; i + 2 < end; i += 3)
                prim.AddTriangle(V(data, i), V(data, i + 1), V(data, i + 2));
        }

        var scene = new SceneBuilder(name);
        scene.AddRigidMesh(mesh, Matrix4x4.Identity);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp.glb";
        scene.ToGltf2().SaveGLB(tmp);
        File.Move(tmp, path, true);
    }

    public static MaterialBuilder Matte(string name, AlphaMode alpha = AlphaMode.OPAQUE) =>
        new MaterialBuilder(name).WithMetallicRoughnessShader().WithMetallicRoughness(0, 1).WithAlpha(alpha);

    static (VertexPositionNormal, VertexColor1Texture1) V(MeshData d, int i)
    {
        var c = d.Colors[i];
        return (new VertexPositionNormal(d.Positions[i], d.Normals[i]),
                new VertexColor1Texture1(new Vector4(c.R, c.G, c.B, c.A) / 255f, d.Uvs[i]));
    }
}
