using System.Numerics;
using System.Text.Json;
using Raylib_cs;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

namespace OneScript;

/// <summary>Modelado procedural: JSON -> triangulos -> modelo Raylib, PNG de 4 vistas y GLB.</summary>
public sealed class OneScriptMesh
{
    const int MaxTriangles = 50_000;
    record struct Vert(Vector3 P, Vector3 N, Color C);
    readonly List<Vert> _verts = new();
    bool _cel = true;
    float _outline = 0.03f;

    public int TriangleCount => _verts.Count / 3;

    public static OneScriptMesh Build(JsonElement spec)
    {
        var mesh = new OneScriptMesh
        {
            _cel = spec.Flag("cel", true),
            _outline = Math.Clamp(spec.Num("outline", 0.03f), 0, 0.5f)
        };
        if (!spec.Has("parts", out var parts) || parts.GetArrayLength() is 0 or > 128)
            throw new ArgumentException("parts debe tener entre 1 y 128 elementos");
        foreach (var part in parts.EnumerateArray()) mesh.AddPart(part);
        if (mesh.TriangleCount == 0) throw new ArgumentException("La malla esta vacia");
        return mesh;
    }

    void AddPart(JsonElement p)
    {
        Vector3 rot = p.Vec("rot", Vector3.Zero) * (MathF.PI / 180);
        var xf = Matrix4x4.CreateFromYawPitchRoll(rot.Y, rot.X, rot.Z) *
                 Matrix4x4.CreateTranslation(p.Vec("pos", Vector3.Zero));
        var color = p.Hex("color", Color.LightGray);
        int seg = Math.Clamp((int)p.Num("segments", 12), 3, 48);
        float bevel = p.Num("bevel", 0.05f);

        // Orienta cada triangulo hacia fuera respecto a un punto interior
        void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 inside)
        {
            var n = Vector3.Cross(b - a, c - a);
            if (n.LengthSquared() < 1e-10f) return;
            if (Vector3.Dot(n, (a + b + c) / 3 - inside) < 0) { (b, c) = (c, b); n = -n; }
            var wn = Vector3.Normalize(Vector3.TransformNormal(n, xf));
            foreach (var v in new[] { a, b, c }) _verts.Add(new Vert(Vector3.Transform(v, xf), wn, color));
            if (TriangleCount > MaxTriangles) throw new InvalidOperationException("Demasiados triangulos");
        }
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 inside)
        {
            Tri(a, b, c, inside);
            Tri(a, c, d, inside);
        }
        void Lathe(params Vector2[] profile)   // x = radio, y = altura
        {
            for (int s = 0; s < seg; s++)
            {
                float a0 = MathF.Tau * s / seg, a1 = MathF.Tau * (s + 1) / seg;
                Vector3 At(Vector2 q, float a) => new(q.X * MathF.Cos(a), q.Y, q.X * MathF.Sin(a));
                for (int i = 0; i + 1 < profile.Length; i++)
                    Quad(At(profile[i], a0), At(profile[i + 1], a0), At(profile[i + 1], a1), At(profile[i], a1), Vector3.Zero);
            }
        }

        switch (p.Str("type"))
        {
            case "box":
            {
                var h = p.Vec("size", Vector3.One) / 2;
                float b = Math.Clamp(bevel, 0, MathF.Min(h.X, MathF.Min(h.Y, h.Z)) * 0.9f);
                // Vertice achaflanado de la esquina s, situado sobre la cara del eje 'axis'
                Vector3 K(int axis, float x, float y, float z)
                {
                    var v = new Vector3(x * (h.X - b), y * (h.Y - b), z * (h.Z - b));
                    v[axis] = (axis == 0 ? x * h.X : axis == 1 ? y * h.Y : z * h.Z);
                    return v;
                }
                float[] S = { -1, 1 };
                foreach (var s in S)
                {
                    Quad(K(0, s, -1, -1), K(0, s, 1, -1), K(0, s, 1, 1), K(0, s, -1, 1), default);
                    Quad(K(1, -1, s, -1), K(1, 1, s, -1), K(1, 1, s, 1), K(1, -1, s, 1), default);
                    Quad(K(2, -1, -1, s), K(2, 1, -1, s), K(2, 1, 1, s), K(2, -1, 1, s), default);
                }
                foreach (var i in S)
                    foreach (var j in S)
                    {
                        Quad(K(0, i, j, -1), K(0, i, j, 1), K(1, i, j, 1), K(1, i, j, -1), default);
                        Quad(K(0, i, -1, j), K(0, i, 1, j), K(2, i, 1, j), K(2, i, -1, j), default);
                        Quad(K(1, -1, i, j), K(1, 1, i, j), K(2, 1, i, j), K(2, -1, i, j), default);
                        foreach (var k in S) Tri(K(0, i, j, k), K(1, i, j, k), K(2, i, j, k), default);
                    }
                break;
            }
            case "sphere":
            {
                float r = p.Num("radius", 0.5f);
                int rings = Math.Max(4, seg / 2 + 1);
                Lathe(Enumerable.Range(0, rings + 1).Select(i =>
                {
                    float a = MathF.PI * i / rings - MathF.PI / 2;
                    return new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r);
                }).ToArray());
                break;
            }
            case "cylinder":
            {
                float r = p.Num("radius", 0.5f), h = p.Num("height", 1) / 2;
                float b = Math.Clamp(bevel, 0, MathF.Min(r, h) * 0.9f);
                Lathe(new(0, -h), new(r - b, -h), new(r, -h + b), new(r, h - b), new(r - b, h), new(0, h));
                break;
            }
            case "extrude":   // perfil circular a lo largo de una curva Catmull-Rom
            {
                if (!p.Has("path", out var pathEl) || pathEl.GetArrayLength() is < 2 or > 64)
                    throw new ArgumentException("path necesita de 2 a 64 puntos");
                var ctrl = pathEl.EnumerateArray().Select(e => e.ToVec()).ToArray();
                var pts = new List<Vector3> { ctrl[0] };
                for (int i = 0; i + 1 < ctrl.Length; i++)
                {
                    Vector3 p0 = ctrl[Math.Max(i - 1, 0)], p1 = ctrl[i], p2 = ctrl[i + 1],
                            p3 = ctrl[Math.Min(i + 2, ctrl.Length - 1)];
                    for (int k = 1; k <= 6; k++)
                    {
                        float t = k / 6f;
                        var q = 0.5f * (2 * p1 + (p2 - p0) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t
                                        + (3 * p1 - p0 - 3 * p2 + p3) * t * t * t);
                        if (Vector3.DistanceSquared(q, pts[^1]) > 1e-8f) pts.Add(q);
                    }
                }
                if (pts.Count < 2) throw new ArgumentException("path sin longitud");

                float r0 = p.Num("radius", 0.1f), r1 = p.Num("radius_end", r0);
                var rings = new Vector3[pts.Count][];
                var side = Vector3.Zero;
                for (int i = 0; i < pts.Count; i++)
                {
                    var tan = Vector3.Normalize(pts[Math.Min(i + 1, pts.Count - 1)] - pts[Math.Max(i - 1, 0)]);
                    side -= tan * Vector3.Dot(side, tan);       // transporte paralelo: sin torsiones
                    if (side.LengthSquared() < 1e-6f)
                        side = Vector3.Cross(tan, MathF.Abs(tan.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
                    side = Vector3.Normalize(side);
                    var up = Vector3.Cross(tan, side);
                    float r = float.Lerp(r0, r1, i / (pts.Count - 1f));
                    rings[i] = Enumerable.Range(0, seg).Select(s => pts[i] +
                        (side * MathF.Cos(MathF.Tau * s / seg) + up * MathF.Sin(MathF.Tau * s / seg)) * r).ToArray();
                }
                for (int s = 0; s < seg; s++)
                {
                    int n = (s + 1) % seg;
                    for (int i = 0; i + 1 < pts.Count; i++)
                        Quad(rings[i][s], rings[i][n], rings[i + 1][n], rings[i + 1][s], (pts[i] + pts[i + 1]) / 2);
                    Tri(pts[0], rings[0][s], rings[0][n], pts[1]);
                    Tri(pts[^1], rings[^1][s], rings[^1][n], pts[^2]);
                }
                break;
            }
            default:
                throw new ArgumentException("type de parte desconocido: " + p.Str("type"));
        }
    }

    // Cel-shading horneado en color de vertice: coste cero en GPU
    Color Shade(Vert v)
    {
        if (!_cel) return v.C;
        float d = Vector3.Dot(v.N, Vector3.Normalize(new(0.4f, 0.8f, 0.5f)));
        float k = d > 0.6f ? 1f : d > 0.05f ? 0.75f : 0.55f;
        return new Color((byte)(v.C.R * k), (byte)(v.C.G * k), (byte)(v.C.B * k), v.C.A);
    }

    public Model ToModel() => Upload(v => v.P, Shade);

    public Model? ToOutline()
    {
        if (_outline <= 0) return null;
        // Casco invertido con normales promediadas por posicion (sin huecos en aristas)
        static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 1000), (int)MathF.Round(p.Y * 1000), (int)MathF.Round(p.Z * 1000));
        var normals = new Dictionary<(int, int, int), Vector3>();
        foreach (var v in _verts) normals[Key(v.P)] = normals.GetValueOrDefault(Key(v.P)) + v.N;
        return Upload(v =>
        {
            var n = normals[Key(v.P)];
            return n.LengthSquared() > 1e-8f ? v.P + Vector3.Normalize(n) * _outline : v.P;
        }, _ => Color.Black);
    }

    public static void DrawOutline(Model m, Vector3 pos, float scale)
    {
        Rlgl.DrawRenderBatchActive();
        Rlgl.SetCullFace(0);      // descarta caras frontales
        Raylib.DrawModel(m, pos, scale, Color.White);
        Rlgl.SetCullFace(1);
    }

    unsafe Model Upload(Func<Vert, Vector3> position, Func<Vert, Color> color)
    {
        var mesh = new Mesh { VertexCount = _verts.Count, TriangleCount = TriangleCount };
        mesh.Vertices = (float*)Raylib.MemAlloc((uint)(_verts.Count * 3 * sizeof(float)));
        mesh.Normals = (float*)Raylib.MemAlloc((uint)(_verts.Count * 3 * sizeof(float)));
        mesh.Colors = (byte*)Raylib.MemAlloc((uint)(_verts.Count * 4));
        for (int i = 0; i < _verts.Count; i++)
        {
            var v = _verts[i];
            ((Vector3*)mesh.Vertices)[i] = position(v);
            ((Vector3*)mesh.Normals)[i] = v.N;
            ((Color*)mesh.Colors)[i] = color(v);
        }
        Raylib.UploadMesh(ref mesh, false);
        return Raylib.LoadModelFromMesh(mesh);
    }

    public void ExportGlb(string path)
    {
        var material = new MaterialBuilder("mat").WithMetallicRoughnessShader()
            .WithMetallicRoughness(0, 1);
        var mesh = new MeshBuilder<VertexPositionNormal, VertexColor1>("mesh");
        var prim = mesh.UsePrimitive(material);
        // Color sin convertir a lineal para que se vea igual al recargarlo en Raylib
        (VertexPositionNormal, VertexColor1) V(Vert v) =>
            (new VertexPositionNormal(v.P, v.N), new VertexColor1(new Vector4(v.C.R, v.C.G, v.C.B, v.C.A) / 255f));
        for (int i = 0; i < _verts.Count; i += 3) prim.AddTriangle(V(_verts[i]), V(_verts[i + 1]), V(_verts[i + 2]));
        var scene = new SceneBuilder();
        scene.AddRigidMesh(mesh, Matrix4x4.Identity);
        scene.ToGltf2().SaveGLB(path);
    }

    /// <summary>Hoja 1024x1024: frente, lado, arriba y perspectiva. Llamar fuera de BeginDrawing.</summary>
    public void RenderViews(string path)
    {
        const int S = 512;
        var min = _verts.Aggregate(new Vector3(float.MaxValue), (a, v) => Vector3.Min(a, v.P));
        var max = _verts.Aggregate(new Vector3(float.MinValue), (a, v) => Vector3.Max(a, v.P));
        var center = (min + max) / 2;
        float size = MathF.Max((max - min).Length(), 0.1f) * 1.1f;

        var views = new (string Name, Vector3 Dir, Vector3 Up, CameraProjection Proj)[]
        {
            ("FRENTE", Vector3.UnitZ, Vector3.UnitY, CameraProjection.Orthographic),
            ("LADO", Vector3.UnitX, Vector3.UnitY, CameraProjection.Orthographic),
            ("ARRIBA", Vector3.UnitY, -Vector3.UnitZ, CameraProjection.Orthographic),
            ("PERSPECTIVA", Vector3.Normalize(new(1, 0.8f, 1)), Vector3.UnitY, CameraProjection.Perspective),
        };

        var model = ToModel();
        var outline = ToOutline();
        var target = Raylib.LoadRenderTexture(S, S);
        var sheet = Raylib.GenImageColor(S * 2, S * 2, Color.RayWhite);
        for (int i = 0; i < views.Length; i++)
        {
            var view = views[i];
            bool ortho = view.Proj == CameraProjection.Orthographic;
            var cam = new Camera3D
            {
                Position = center + view.Dir * size * (ortho ? 2 : 1.4f),
                Target = center, Up = view.Up, Projection = view.Proj, FovY = ortho ? size : 45
            };
            Raylib.BeginTextureMode(target);
            Raylib.ClearBackground(Color.RayWhite);
            Raylib.BeginMode3D(cam);
            Raylib.DrawModel(model, Vector3.Zero, 1, Color.White);
            if (outline is { } o) DrawOutline(o, Vector3.Zero, 1);
            Raylib.EndMode3D();
            Raylib.EndTextureMode();

            var img = Raylib.LoadImageFromTexture(target.Texture);
            Raylib.ImageFlipVertical(ref img);
            int x = i % 2 * S, y = i / 2 * S;
            Raylib.ImageDraw(ref sheet, img, new Rectangle(0, 0, S, S), new Rectangle(x, y, S, S), Color.White);
            Raylib.ImageDrawText(ref sheet, view.Name, x + 10, y + 10, 20, Color.DarkGray);
            Raylib.UnloadImage(img);
        }
        bool ok = Raylib.ExportImage(sheet, path);
        Raylib.UnloadImage(sheet);
        Raylib.UnloadRenderTexture(target);
        Raylib.UnloadModel(model);
        if (outline is { } om) Raylib.UnloadModel(om);
        if (!ok) throw new IOException("No se pudo guardar " + path);
    }
}
