using System.Numerics;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

namespace OneScript.Meshes;

public static class GltfExporter
{
    public static void Export(MeshData data, string path, string name = "mesh")
    {
        if (data.TriangleCount == 0) throw new InvalidOperationException("No hay triangulos para exportar");
        var material = new MaterialBuilder(name + "_mat")
            .WithMetallicRoughnessShader()
            .WithMetallicRoughness(0, 1)
            .WithAlpha(data.HasTransparency ? AlphaMode.BLEND : AlphaMode.OPAQUE);

        var mesh = new MeshBuilder<VertexPositionNormal, VertexColor1>(name);
        var prim = mesh.UsePrimitive(material);
        for (int i = 0; i + 2 < data.VertexCount; i += 3)
            prim.AddTriangle(V(data, i), V(data, i + 1), V(data, i + 2));

        var scene = new SceneBuilder(name);
        scene.AddRigidMesh(mesh, Matrix4x4.Identity);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp.glb";
        scene.ToGltf2().SaveGLB(tmp);
        File.Move(tmp, path, true);
    }

    static (VertexPositionNormal, VertexColor1) V(MeshData d, int i)
    {
        var c = d.Colors[i];
        return (new VertexPositionNormal(d.Positions[i], d.Normals[i]),
                new VertexColor1(new Vector4(c.R, c.G, c.B, c.A) / 255f));
    }
}
