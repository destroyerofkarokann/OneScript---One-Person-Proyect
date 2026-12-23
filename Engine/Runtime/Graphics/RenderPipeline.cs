using System.Numerics;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Graphics;

public enum RenderStage { Skybox, Opaque, Instanced, CelShading, Outlines, Transparent, Particles, DebugGizmos, Editor, RuntimeUI }

public readonly struct RenderContext
{
    public readonly Camera3D Camera;
    public readonly int Width;
    public readonly int Height;
    public readonly float Dt;
    public readonly Frustum Frustum;

    public RenderContext(Camera3D camera, int width, int height, float dt, Frustum frustum)
    {
        Camera = camera;
        Width = width;
        Height = height;
        Dt = dt;
        Frustum = frustum;
    }
}

public struct Frustum
{
    Vector4 _left, _right, _bottom, _top, _near, _far;

    public const float Near = 0.05f;
    public const float Far = 1000f;

    public static Frustum FromCamera(Camera3D cam, float aspect)
    {
        var target = cam.Target;
        if (Vector3.DistanceSquared(cam.Position, target) < 1e-8f) target = cam.Position + Vector3.UnitZ;
        var up = cam.Up.LengthSquared() > 1e-6f ? cam.Up : Vector3.UnitY;
        var view = Matrix4x4.CreateLookAt(cam.Position, target, up);
        var proj = cam.Projection == CameraProjection.Orthographic
            ? Matrix4x4.CreateOrthographic(cam.FovY * aspect, cam.FovY, Near, Far)
            : Matrix4x4.CreatePerspectiveFieldOfView(Math.Clamp(cam.FovY, 1f, 179f) * MathUtil.Deg2Rad, MathF.Max(aspect, 0.01f), Near, Far);
        var m = view * proj;
        return new Frustum
        {
            _left = new Vector4(m.M14 + m.M11, m.M24 + m.M21, m.M34 + m.M31, m.M44 + m.M41),
            _right = new Vector4(m.M14 - m.M11, m.M24 - m.M21, m.M34 - m.M31, m.M44 - m.M41),
            _bottom = new Vector4(m.M14 + m.M12, m.M24 + m.M22, m.M34 + m.M32, m.M44 + m.M42),
            _top = new Vector4(m.M14 - m.M12, m.M24 - m.M22, m.M34 - m.M32, m.M44 - m.M42),
            _near = new Vector4(m.M13, m.M23, m.M33, m.M43),
            _far = new Vector4(m.M14 - m.M13, m.M24 - m.M23, m.M34 - m.M33, m.M44 - m.M43),
        };
    }

    public readonly bool Intersects(in BoundingBox b) =>
        Inside(_left, b) && Inside(_right, b) && Inside(_bottom, b) && Inside(_top, b) && Inside(_near, b) && Inside(_far, b);

    public readonly bool Intersects(Vector3 center, float radius)
    {
        var box = new BoundingBox(center - new Vector3(radius), center + new Vector3(radius));
        return Intersects(box);
    }

    static bool Inside(Vector4 p, in BoundingBox b)
    {
        float x = p.X >= 0 ? b.Max.X : b.Min.X;
        float y = p.Y >= 0 ? b.Max.Y : b.Min.Y;
        float z = p.Z >= 0 ? b.Max.Z : b.Min.Z;
        return p.X * x + p.Y * y + p.Z * z + p.W >= 0;
    }
}

public sealed class RenderPipeline
{
    struct DrawItem
    {
        public ModelAsset Asset;
        public Matrix4x4 Transform;
        public Color Color;
        public float Distance;
        public Shading Shading;
        public float Outline;
        public Color OutlineColor;
        public Vector4 Wave;
    }

    sealed class BackToFront : IComparer<DrawItem>
    {
        public static readonly BackToFront Instance = new();
        public int Compare(DrawItem a, DrawItem b) => b.Distance.CompareTo(a.Distance);
    }

    readonly List<Action<RenderContext>>[] _hooks;
    readonly ShaderLibrary _shaders;
    readonly AssetCache _assets;
    DrawItem[] _opaque = new DrawItem[1024];
    DrawItem[] _cel = new DrawItem[256];
    DrawItem[] _outlined = new DrawItem[256];
    DrawItem[] _transparent = new DrawItem[256];
    int _opaqueCount, _celCount, _outlinedCount, _transparentCount;

    public bool FrustumCulling = true;
    public int DrawCalls { get; private set; }
    public int Visible { get; private set; }
    public int Culled { get; private set; }
    public Frustum LastFrustum { get; private set; }

    public RenderPipeline(ShaderLibrary shaders, AssetCache assets)
    {
        _shaders = shaders;
        _assets = assets;
        _hooks = new List<Action<RenderContext>>[Enum.GetValues<RenderStage>().Length];
        for (int i = 0; i < _hooks.Length; i++) _hooks[i] = new List<Action<RenderContext>>(2);
    }

    public void AddHook(RenderStage stage, Action<RenderContext> draw) => _hooks[(int)stage].Add(draw);

    public bool RemoveHook(RenderStage stage, Action<RenderContext> draw) => _hooks[(int)stage].Remove(draw);

    public void CountDrawCalls(int count) => DrawCalls += count;

    public void Render(SceneManager scene, EnvironmentSystem env, Camera3D cam, int width, int height, float dt, float time)
    {
        DrawCalls = 0;
        Visible = 0;
        Culled = 0;
        _opaqueCount = _celCount = _outlinedCount = _transparentCount = 0;

        var frustum = Frustum.FromCamera(cam, height > 0 ? (float)width / height : 1f);
        LastFrustum = frustum;
        var ctx = new RenderContext(cam, width, height, dt, frustum);

        Collect(scene, cam.Position, frustum);

        env.DrawSkybox(cam, width, height);
        RunHooks(RenderStage.Skybox, ctx);
        _shaders.SetLighting(env.Lighting(cam.Position, time));

        Raylib.BeginMode3D(cam);
        for (int i = 0; i < _opaqueCount; i++) Draw(_opaque[i]);
        RunHooks(RenderStage.Opaque, ctx);
        RunHooks(RenderStage.Instanced, ctx);

        for (int i = 0; i < _celCount; i++) Draw(_cel[i]);
        RunHooks(RenderStage.CelShading, ctx);

        if (_outlinedCount > 0 && _shaders.OutlineReady)
        {
            ShaderLibrary.BeginOutlinePass();
            for (int i = 0; i < _outlinedCount; i++)
            {
                ref var item = ref _outlined[i];
                _shaders.DrawOutline(item.Asset, item.Transform, item.Outline, item.OutlineColor);
                DrawCalls += item.Asset.OutlineMeshes!.Length;
            }
            ShaderLibrary.EndOutlinePass();
        }
        RunHooks(RenderStage.Outlines, ctx);

        if (_transparentCount > 1) Array.Sort(_transparent, 0, _transparentCount, BackToFront.Instance);
        for (int i = 0; i < _transparentCount; i++) Draw(_transparent[i]);
        RunHooks(RenderStage.Transparent, ctx);
        RunHooks(RenderStage.Particles, ctx);

        DebugDraw.Render(scene, dt);
        RunHooks(RenderStage.DebugGizmos, ctx);
        RunHooks(RenderStage.Editor, ctx);
        Raylib.EndMode3D();

        RunHooks(RenderStage.RuntimeUI, ctx);
    }

    void Collect(SceneManager scene, Vector3 eye, in Frustum frustum)
    {
        var list = scene.Entities;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            var r = e.GetComponent<MeshRenderer>();
            if (r == null || !r.Enabled || !r.Visible || r.Asset == null || r.Color.A == 0) continue;
            if (!e.ActiveInHierarchy) continue;

            var world = r.Asset.BaseTransform * e.WorldMatrix;
            var bounds = MathUtil.TransformBounds(r.Asset.Bounds, world);
            if (r.Outline > 0)
            {
                var pad = new Vector3(r.Outline * MathUtil.MaxScale(world));
                bounds = new BoundingBox(bounds.Min - pad, bounds.Max + pad);
            }
            if (FrustumCulling && !frustum.Intersects(bounds))
            {
                Culled++;
                continue;
            }
            Visible++;

            var item = new DrawItem
            {
                Asset = r.Asset,
                Transform = MathUtil.ToRaylib(world),
                Color = r.Color,
                Distance = Vector3.DistanceSquared(eye, (bounds.Min + bounds.Max) * 0.5f),
                Shading = r.Shading,
                Outline = r.Outline > 0 ? r.Outline / MathF.Max(MathUtil.MaxScale(world), 1e-4f) : 0,
                OutlineColor = r.OutlineColor,
                Wave = r.WaveParams
            };

            if (r.IsTransparent) Push(ref _transparent, ref _transparentCount, item);
            else if (r.Shading == Shading.Cel) Push(ref _cel, ref _celCount, item);
            else Push(ref _opaque, ref _opaqueCount, item);

            if (item.Outline > 0 && !r.IsTransparent && _assets.EnsureOutline(r.Asset))
                Push(ref _outlined, ref _outlinedCount, item);
        }
    }

    static void Push(ref DrawItem[] array, ref int count, in DrawItem item)
    {
        if (count == array.Length) Array.Resize(ref array, array.Length * 2);
        array[count++] = item;
    }

    void Draw(in DrawItem item)
    {
        var model = item.Asset.Model;
        model.Transform = item.Transform;
        ShaderLibrary.Assign(model, _shaders.Get(item.Shading));
        if (item.Shading == Shading.Water) _shaders.SetWave(item.Wave);
        Raylib.DrawModel(model, Vector3.Zero, 1f, item.Color);
        DrawCalls += model.MeshCount;
    }

    void RunHooks(RenderStage stage, in RenderContext ctx)
    {
        var list = _hooks[(int)stage];
        for (int i = 0; i < list.Count; i++)
        {
            try { list[i](ctx); }
            catch (Exception ex) { Log.Exception($"Render {stage}", ex); }
        }
    }
}
