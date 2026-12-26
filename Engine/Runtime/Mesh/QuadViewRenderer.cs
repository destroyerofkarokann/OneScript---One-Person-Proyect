using System.Numerics;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Meshes;

public static class QuadViewRenderer
{
    public const int SheetSize = 1024;
    const int Cell = SheetSize / 2;

    static readonly Color Background = new(236, 239, 243, 255);
    static readonly Color Label = new(70, 76, 88, 255);
    static readonly Color Measure = new(28, 110, 200, 255);

    static void Dimension(ref Image sheet, float x0, float y0, float x1, float y1, string text)
    {
        bool vertical = x0 == x1;
        Vector2 a = new(x0, y0), b = new(x1, y1), tick = vertical ? new Vector2(5, 0) : new Vector2(0, 5);
        Raylib.ImageDrawLineV(ref sheet, a, b, Measure);
        Raylib.ImageDrawLineV(ref sheet, a - tick, a + tick, Measure);
        Raylib.ImageDrawLineV(ref sheet, b - tick, b + tick, Measure);
        var label = Raylib.ImageText(text, 20, Measure);
        if (vertical) Raylib.ImageRotateCCW(ref label);
        var mid = (a + b) * 0.5f;
        float x = vertical ? mid.X - label.Width - 5 : mid.X - label.Width * 0.5f, y = vertical ? mid.Y - label.Height * 0.5f : mid.Y + 6;
        Raylib.ImageDraw(ref sheet, label, new Rectangle(0, 0, label.Width, label.Height), new Rectangle(x, y, label.Width, label.Height), Color.White);
        Raylib.UnloadImage(label);
    }

    public static void Render(MeshData data, ShaderLibrary shaders, string path, Shading shading = Shading.Cel, float outline = 0.02f, Color? outlineColor = null, bool wireframe = false)
    {
        var bounds = data.Bounds;
        var center = (bounds.Min + bounds.Max) * 0.5f;
        var size = Vector3.Max(bounds.Max - bounds.Min, new Vector3(0.01f));
        float radius = MathF.Max(size.Length() * 0.5f, 0.05f);

        var views = new (string Name, Vector3 Dir, Vector3 Up, bool Ortho, float Extent)[]
        {
            ("FRENTE", Vector3.UnitZ, Vector3.UnitY, true, MathF.Max(size.X, size.Y)),
            ("PERFIL", -Vector3.UnitX, Vector3.UnitY, true, MathF.Max(size.Z, size.Y)),
            ("SUPERIOR", Vector3.UnitY, -Vector3.UnitZ, true, MathF.Max(size.X, size.Z)),
            ("PERSPECTIVA 45", Vector3.Normalize(new Vector3(1, 0.75f, 1)), Vector3.UnitY, false, radius),
        };

        var mesh = data.ToMesh();
        var model = Raylib.LoadModelFromMesh(mesh);
        ShaderLibrary.Assign(model, shaders.Get(shading));
        Raylib_cs.Mesh outlineMesh = default;
        bool hasOutline = outline > 0 && shaders.OutlineReady && OutlineMesh.TryBuild(mesh, out outlineMesh);
        var target = Raylib.LoadRenderTexture(Cell, Cell);
        var sheet = Raylib.GenImageColor(SheetSize, SheetSize, Background);
        float maxDim = MathF.Max(size.X, MathF.Max(size.Y, size.Z));

        try
        {
            for (int i = 0; i < views.Length; i++)
            {
                var v = views[i];
                float scaledOutline = outline * (v.Ortho ? v.Extent : maxDim) / maxDim;
                var cam = new Camera3D
                {
                    Up = v.Up,
                    Target = center,
                    Projection = v.Ortho ? CameraProjection.Orthographic : CameraProjection.Perspective,
                    FovY = v.Ortho ? v.Extent * 1.38f + scaledOutline * 2 : 40f,
                    Position = center + v.Dir * (v.Ortho ? radius * 4f : radius / MathF.Sin(20f * MathF.PI / 180f) * 1.1f)
                };

                shaders.SetLighting(new LightingParams
                {
                    SunDirection = Vector3.Normalize(new Vector3(-0.45f, -0.8f, -0.6f)),
                    SunColor = new Vector3(1f, 0.97f, 0.92f),
                    Ambient = new Vector3(0.38f, 0.4f, 0.46f),
                    Shadow = new Vector3(0.52f, 0.55f, 0.68f),
                    FogColor = Vector3.One,
                    FogDensity = 0f,
                    ViewPosition = cam.Position,
                    Time = 0f,
                    CelSoftness = 0.03f
                });
                shaders.SetShadow(null);
                shaders.SetLights(null);
                shaders.SetSceneDepth(0, Cell, Cell);
                shaders.SetSurface(shading, Surface.Plain with { Rim = new Vector4(1f, 1f, 1f, 0.2f), RimPower = 3.5f });
                if (shading == Shading.Water) shaders.SetWater(new WaterLook(Vector4.Zero, new Vector4(0.1f, 0.25f, 0.4f, 2.5f), Vector4.Zero, 0f));

                Raylib.BeginTextureMode(target);
                Raylib.ClearBackground(Background);
                Raylib.BeginMode3D(cam);
                Raylib.DrawModel(model, Vector3.Zero, 1f, Color.White);
                if (wireframe) Raylib.DrawModelWires(model, Vector3.Zero, 1f, Color.Black);
                if (hasOutline)
                {
                    ShaderLibrary.BeginOutlinePass();
                    shaders.SetOutline(scaledOutline, outlineColor ?? Color.Black);
                    Raylib.DrawMesh(outlineMesh, shaders.OutlineMaterial, Matrix4x4.Identity);
                    ShaderLibrary.EndOutlinePass();
                }
                Raylib.EndMode3D();
                Raylib.EndTextureMode();

                var img = Raylib.LoadImageFromTexture(target.Texture);
                Raylib.ImageFlipVertical(ref img);
                int x = i % 2 * Cell, y = i / 2 * Cell;
                Raylib.ImageDraw(ref sheet, img, new Rectangle(0, 0, Cell, Cell), new Rectangle(x, y, Cell, Cell), Color.White);
                Raylib.ImageDrawRectangleLines(ref sheet, new Rectangle(x, y, Cell, Cell), 1, new Color(200, 205, 212, 255));
                Raylib.ImageDrawText(ref sheet, v.Name, x + 12, y + 10, 20, Label);
                Raylib.UnloadImage(img);
                if (!v.Ortho) continue;
                float scale = Cell / cam.FovY;
                float w = (i == 1 ? size.Z : size.X) * scale * 0.5f, h = (i == 2 ? size.Z : size.Y) * scale * 0.5f;
                int cx = x + Cell / 2, cy = y + Cell / 2;
                Dimension(ref sheet, cx - w, cy + h + 14, cx + w, cy + h + 14, i == 1 ? $"Depth {size.Z:0.00} m" : $"Width {size.X:0.00} m");
                Dimension(ref sheet, cx - w - 14, cy - h, cx - w - 14, cy + h, i == 2 ? $"Depth {size.Z:0.00} m" : $"Height {size.Y:0.00} m");
            }

            var s = size;
            Raylib.ImageDrawText(ref sheet, $"{s.X:0.00} x {s.Y:0.00} x {s.Z:0.00}  |  {data.TriangleCount} tris", 12, SheetSize - 26, 20, Label);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!Raylib.ExportImage(sheet, path)) throw new IOException($"No se pudo guardar {path}");
        }
        finally
        {
            Raylib.UnloadImage(sheet);
            Raylib.UnloadRenderTexture(target);
            if (hasOutline) Raylib.UnloadMesh(outlineMesh);
            Raylib.UnloadModel(model);
        }
    }
}
