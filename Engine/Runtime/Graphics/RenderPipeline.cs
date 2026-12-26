using System.Numerics;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Graphics;

public enum RenderStage { Skybox, Opaque, Instanced, CelShading, Outlines, Transparent, Particles, DebugGizmos, Editor, RuntimeUI, Shadows }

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

public sealed class RenderPipeline : IDisposable
{
    struct DrawItem
    {
        public MeshRenderer Renderer;
        public ModelAsset Asset;
        public Matrix4x4 Transform;
        public float Distance;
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
    DrawItem[] _casters = new DrawItem[256];
    int _opaqueCount, _celCount, _outlinedCount, _transparentCount, _casterCount;
    bool _waterVisible;
    readonly ShadowMap _shadowMap = new();
    readonly LightSet _lights = new();
    readonly PostProcessPipeline _post = new();
    readonly ProceduralSky _sky = new();

    const int AlbedoMap = 0;
    const int NormalMapIndex = 2;

    public bool FrustumCulling = true;
    public int DrawCalls { get; private set; }
    public int Visible { get; private set; }
    public int Culled { get; private set; }
    public int ShadowCasters => _casterCount;
    public int Lights => _lights.Count;
    public bool ShadowsActive { get; private set; }
    public bool Offscreen { get; private set; }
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

    public void Render(SceneManager scene, EnvironmentSystem env, Camera3D cam, RenderTexture2D? output, int width, int height, float dt, float time)
    {
        DrawCalls = 0;
        Visible = 0;
        Culled = 0;
        _opaqueCount = _celCount = _outlinedCount = _transparentCount = _casterCount = 0;
        _waterVisible = false;

        var frustum = Frustum.FromCamera(cam, height > 0 ? (float)width / height : 1f);
        LastFrustum = frustum;
        var ctx = new RenderContext(cam, width, height, dt, frustum);

        ShadowsActive = _shaders.ShadowsReady && _shadowMap.Prepare(env, cam);
        Collect(scene, cam.Position, frustum);
        if (ShadowsActive) DrawShadows(dt);

        Offscreen = (env.Post.Enabled || _waterVisible) && _post.Resize(width, height);
        if (Offscreen) Raylib.BeginTextureMode(_post.Scene);
        else if (output is { } direct) Raylib.BeginTextureMode(direct);

        _sky.Draw(env, cam, width, height, time);
        RunHooks(RenderStage.Skybox, ctx);
        _shaders.SetLighting(env.Lighting(cam.Position, time));
        _shaders.SetShadow(ShadowsActive ? _shadowMap : null);
        _shaders.SetLights(_lights);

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
                _shaders.DrawOutline(item.Asset, item.Transform, item.Renderer.Outline, item.Renderer.OutlineColor);
                DrawCalls += item.Asset.OutlineMeshes!.Length;
            }
            ShaderLibrary.EndOutlinePass();
        }
        RunHooks(RenderStage.Outlines, ctx);

        if (_waterVisible)
        {
            if (Offscreen)
            {
                Raylib.EndMode3D();
                Raylib.EndTextureMode();
                _post.CopyDepth();
                Raylib.BeginTextureMode(_post.Scene);
                Raylib.BeginMode3D(cam);
            }
            _shaders.SetSceneDepth(Offscreen ? _post.DepthTexture : 0, width, height);
        }

        if (_transparentCount > 1) Array.Sort(_transparent, 0, _transparentCount, BackToFront.Instance);
        for (int i = 0; i < _transparentCount; i++) Draw(_transparent[i]);
        RunHooks(RenderStage.Transparent, ctx);
        RunHooks(RenderStage.Particles, ctx);

        if (Offscreen)
        {
            Raylib.EndMode3D();
            Raylib.EndTextureMode();
            _post.Apply(env.Post, output);
            Raylib.BeginMode3D(cam);
        }

        DebugDraw.Render(scene, dt);
        RunHooks(RenderStage.DebugGizmos, ctx);
        RunHooks(RenderStage.Editor, ctx);
        Raylib.EndMode3D();

        RunHooks(RenderStage.RuntimeUI, ctx);
        if (output != null) Raylib.EndTextureMode();
    }

    void DrawShadows(float dt)
    {
        _shadowMap.Begin();
        var material = _shaders.ShadowMaterial;
        for (int i = 0; i < _casterCount; i++)
        {
            ref var item = ref _casters[i];
            DrawMeshes(item.Asset.Model, material, item.Transform);
            DrawCalls += item.Asset.MeshCount;
        }
        RunHooks(RenderStage.Shadows, new RenderContext(_shadowMap.Camera, 0, 0, dt, _shadowMap.Frustum));
        ShadowMap.End();
    }

    public static unsafe void DrawMeshes(Model model, Material material, in Matrix4x4 transform)
    {
        for (int m = 0; m < model.MeshCount; m++) Raylib.DrawMesh(model.Meshes[m], material, transform);
    }

    public void Dispose()
    {
        _shadowMap.Dispose();
        _post.Dispose();
        _sky.Dispose();
    }
    void Collect(SceneManager scene, Vector3 eye, in Frustum frustum)
    {
        var list = scene.Entities;
        _lights.Clear();
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (e.GetComponent<LightComponent>() is { } light && e.ActiveInHierarchy) _lights.Add(light, eye, frustum);
            var r = e.GetComponent<MeshRenderer>();
            if (r == null || !r.Enabled || !r.Visible || r.Asset == null || r.Color.A == 0) continue;
            if (!e.ActiveInHierarchy) continue;

            r.Deformer?.Prepare(r.Asset);
            var world = r.Asset.BaseTransform * e.WorldMatrix;
            var bounds = MathUtil.TransformBounds(r.Asset.Bounds, world);
            if (r.Outline > 0)
            {
                var pad = new Vector3(r.Outline);
                bounds = new BoundingBox(bounds.Min - pad, bounds.Max + pad);
            }
            bool seen = !FrustumCulling || frustum.Intersects(bounds);
            bool casts = ShadowsActive && r.CastShadows && !r.IsTransparent && _shadowMap.Frustum.Intersects(bounds);
            if (!seen) Culled++;
            else Visible++;
            if (!seen && !casts) continue;
            r.Deformer?.Deform(r.Asset);

            var item = new DrawItem
            {
                Renderer = r,
                Asset = r.Asset,
                Transform = MathUtil.ToRaylib(world),
                Distance = Vector3.DistanceSquared(eye, (bounds.Min + bounds.Max) * 0.5f)
            };
            if (casts) Push(ref _casters, ref _casterCount, item);
            if (!seen) continue;

            if (r.Shading == Shading.Water) _waterVisible = true;
            if (r.IsTransparent) Push(ref _transparent, ref _transparentCount, item);
            else if (r.Shading == Shading.Cel) Push(ref _cel, ref _celCount, item);
            else Push(ref _opaque, ref _opaqueCount, item);

            if (r.Outline > 0 && !r.IsTransparent && _assets.EnsureOutline(r.Asset))
                Push(ref _outlined, ref _outlinedCount, item);
        }
    }
    static void Push(ref DrawItem[] array, ref int count, in DrawItem item)
    {
        if (count == array.Length) Array.Resize(ref array, array.Length * 2);
        array[count++] = item;
    }

    unsafe void Draw(in DrawItem item)
    {
        var r = item.Renderer;
        var model = item.Asset.Model;
        model.Transform = item.Transform;
        ShaderLibrary.Assign(model, _shaders.Get(r.Shading));
        _shaders.SetSurface(r.Shading, r.Surface);
        if (r.Shading == Shading.Water) _shaders.SetWater(r.WaterLook);

        if (r.TextureAsset == null && r.NormalAsset == null) Raylib.DrawModel(model, Vector3.Zero, 1f, r.Color);
        else
        {
            int count = Math.Min(model.MaterialCount, 64);
            var saved = stackalloc Texture2D[count * 2];
            for (int i = 0; i < count; i++)
            {
                var maps = model.Materials[i].Maps;
                saved[i * 2] = maps[AlbedoMap].Texture;
                saved[i * 2 + 1] = maps[NormalMapIndex].Texture;
                if (r.TextureAsset is { } albedo) maps[AlbedoMap].Texture = albedo.Texture;
                if (r.NormalAsset is { } normal) maps[NormalMapIndex].Texture = normal.Texture;
            }
            Raylib.DrawModel(model, Vector3.Zero, 1f, r.Color);
            for (int i = 0; i < count; i++)
            {
                var maps = model.Materials[i].Maps;
                maps[AlbedoMap].Texture = saved[i * 2];
                maps[NormalMapIndex].Texture = saved[i * 2 + 1];
            }
        }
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
