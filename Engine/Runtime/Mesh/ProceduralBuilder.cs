using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using OneScript.Modeling;
using Raylib_cs;

namespace OneScript.Meshes;

public static class ProceduralBuilder
{
    public const int MaxTriangles = FormaMesh.MaxTriangles;
    public const int MaxParts = 256;
    public static readonly string[] PartTypes = { "box", "sphere", "cylinder", "cone", "prism", "capsule", "torus", "extrude" };

    public static MeshData Build(JsonElement recipe)
    {
        if (!recipe.Has("parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("La receta necesita 'parts': [ {type, ...}, ... ]");
        int count = parts.GetArrayLength();
        if (count is 0 or > MaxParts) throw new ArgumentException($"'parts' debe tener entre 1 y {MaxParts} elementos");

        var mesh = new FormaMesh();
        int index = 0;
        foreach (var part in parts.EnumerateArray())
        {
            try
            {
                mesh.Append(BuildPart(part));
                mesh.CheckSize();
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                throw new ArgumentException($"parts[{index}] ({part.Str("type", "?")}): {ex.Message}", ex);
            }
            index++;
        }
        if (mesh.F.Count == 0) throw new ArgumentException("La malla resultante esta vacia");
        return FormaBake.Bake(mesh, new BakeOptions { Occlusion = Math.Clamp(recipe.Num("ao", 0f), 0f, 1f), Curvature = 0f });
    }

    static FormaMesh BuildPart(JsonElement p)
    {
        string type = p.Str("type").ToLowerInvariant();
        var color = p.Col("color", new Color(200, 200, 200, 255));
        var xf = MathUtil.Trs(p.Vec3("position", Vector3.Zero), p.Rot("rotation", Quaternion.Identity), p.Scale3("scale", Vector3.One));
        int segments = Math.Clamp(p.Int("segments", type is "sphere" or "capsule" or "torus" ? 20 : 16), 3, 64);
        FormaMesh mesh;

        switch (type)
        {
            case "box":
            {
                mesh = FormaShapes.Box(p.Scale3("size", Vector3.One));
                var h = Vector3.Abs(p.Scale3("size", Vector3.One)) * 0.5f;
                float min = MathF.Min(h.X, MathF.Min(h.Y, h.Z)), bevel = Bevel(p, min * 0.12f, min * 0.9f);
                if (bevel > 0) mesh = FormaOps.Bevel(mesh, FormaSelect.Edges(mesh, "edges"), bevel, 1, out _);
                break;
            }
            case "sphere":
                mesh = FormaShapes.Sphere(Positive(p.Num("radius", 0.5f), "radius"), Math.Max(segments, 8));
                break;
            case "cylinder":
            case "cone":
            case "prism":
            {
                float r = Positive(p.Num("radius", 0.5f), "radius");
                float h = Positive(p.Num("height", 1f), "height");
                float top = MathF.Max(0, p.Num("radiusTop", type == "cone" ? 0f : r)), small = MathF.Min(r, h * 0.5f);
                float bevel = Bevel(p, small * (type == "cylinder" ? 0.12f : type == "cone" ? 0.08f : 0.1f), small * 0.9f);
                mesh = Frustum(r, top, h, bevel, type == "prism" ? Math.Clamp(p.Int("sides", 6), 3, 32) : segments);
                break;
            }
            case "capsule":
            {
                float r = Positive(p.Num("radius", 0.3f), "radius");
                mesh = FormaShapes.Capsule(r, MathF.Max(p.Num("height", 1.2f), r * 2), segments);
                break;
            }
            case "torus":
                mesh = FormaShapes.Torus(Positive(p.Num("radius", 0.5f), "radius"), Positive(p.Num("tube", 0.15f), "tube"), segments, Math.Clamp(p.Int("sides", 12), 3, 48));
                break;
            case "extrude":
            {
                if (!p.Has("path", out var pathEl) || pathEl.ValueKind != JsonValueKind.Array || pathEl.GetArrayLength() is < 2 or > 64)
                    throw new ArgumentException("'path' necesita de 2 a 64 puntos [x,y,z]");
                var ctrl = pathEl.EnumerateArray().Select(e => e.ToVec3("path")).ToArray();
                float r0 = Positive(p.Num("radius", 0.1f), "radius");
                mesh = FormaShapes.Sweep(FormaShapes.Section("circle", r0, segments), ctrl, PathCurve.Catmull, 6, new[] { 1f, MathF.Max(0, p.Num("radiusEnd", r0)) / r0 });
                break;
            }
            default:
                throw new ArgumentException($"type desconocido '{type}' (usa {string.Join(", ", PartTypes)})");
        }

        float smooth = p.Flag("smooth", type is not ("box" or "prism")) ? Math.Clamp(p.Num("smoothAngle", 50f), 0f, 180f) : 0f;
        foreach (var f in mesh.F)
        {
            f.Color = color;
            f.Smooth = smooth;
        }
        mesh.Transform(xf);
        return mesh;
    }

    static FormaMesh Frustum(float bottom, float top, float height, float bevel, int segments)
    {
        float h = height * 0.5f, bb = MathF.Min(bevel, bottom * 0.9f), bt = MathF.Min(bevel, top * 0.9f);
        var profile = new List<Vector2>();
        if (bb > 0) profile.Add(new(bottom - bb, -h));
        profile.Add(new(bottom, -h + MathF.Max(bb, 0)));
        if (top > 0)
        {
            profile.Add(new(top, h - bt));
            if (bt > 0) profile.Add(new(top - bt, h));
        }
        else profile.Add(new(0, h));
        return FormaShapes.Lathe(profile, segments, 360f, 0f);
    }

    static float Bevel(JsonElement p, float auto, float max)
    {
        float b = p.Has("bevel") ? p.Num("bevel") : auto;
        return Math.Clamp(b, 0f, MathF.Max(max, 0f));
    }

    static float Positive(float v, string key) => v > 0 ? v : throw JsonUtil.Bad(key, "mayor que 0");
}
