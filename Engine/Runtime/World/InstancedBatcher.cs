using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.World;

public sealed class ScatterComponent : Component
{
    public override string TypeName => "Scatter";

    public string Source = "prim:cube";
    public int Count = 100;
    public Vector2 Area = new(40, 40);
    public bool Circle;
    public int Seed = 7;
    public float ScaleMin = 0.8f;
    public float ScaleMax = 1.2f;
    public bool RandomYaw = true;
    public bool OnTerrain = true;
    public float MinHeight = float.MinValue;
    public float MaxHeight = float.MaxValue;
    public Color Color = Color.White;
    public Shading Shading = Shading.Cel;
    public float CullDistance = 200f;
    public float ClearRadius;
    public bool CastShadows = true;

    public ModelAsset? Asset { get; private set; }
    internal Matrix4x4[] Instances = Array.Empty<Matrix4x4>();
    internal Vector3[] Centers = Array.Empty<Vector3>();
    internal float[] Radii = Array.Empty<float>();
    internal int Placed;
    internal int BuiltHash;

    public void SetSource(string source)
    {
        source = MeshRenderer.Normalize(source);
        if (Entity == null)
        {
            Source = source;
            return;
        }
        var cache = Entity.Scene.Assets;
        if (Asset != null && string.Equals(cache.KeyFor(source), Asset.Key, StringComparison.OrdinalIgnoreCase)) return;
        var next = cache.AcquireModel(source);
        cache.Release(Asset);
        Asset = next;
        Source = source;
        BuiltHash = 0;
    }

    protected internal override void OnAttach()
    {
        Asset = Entity.Scene.Assets.AcquireModel(Source);
        Entity.Scene.Engine?.Instancing.Register(this);
    }

    protected internal override void OnDetach()
    {
        Entity.Scene.Engine?.Instancing.Unregister(this);
        Entity.Scene.Assets.Release(Asset);
        Asset = null;
    }

    internal int SettingsHash(int terrainHash)
    {
        var h = new HashCode();
        h.Add(Source); h.Add(Count); h.Add(Area); h.Add(Circle); h.Add(Seed); h.Add(ScaleMin); h.Add(ScaleMax);
        h.Add(RandomYaw); h.Add(OnTerrain); h.Add(MinHeight); h.Add(MaxHeight); h.Add(ClearRadius); h.Add(Entity.WorldMatrix); h.Add(terrainHash);
        return h.ToHashCode() | 1;
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("model", Source);
        w.WriteNumber("count", Count);
        w.WriteVec2("area", Area);
        w.WriteBoolean("circle", Circle);
        w.WriteNumber("seed", Seed);
        w.WriteStartArray("scaleRange");
        w.WriteNumberValue(ScaleMin);
        w.WriteNumberValue(ScaleMax);
        w.WriteEndArray();
        w.WriteBoolean("randomYaw", RandomYaw);
        w.WriteBoolean("onTerrain", OnTerrain);
        if (MinHeight > float.MinValue) w.WriteNumber("minHeight", MinHeight);
        if (MaxHeight < float.MaxValue) w.WriteNumber("maxHeight", MaxHeight);
        w.WriteColor("color", Color);
        w.WriteString("shading", Shading.ToString().ToLowerInvariant());
        w.WriteNumber("cullDistance", CullDistance);
        w.WriteNumber("clearRadius", ClearRadius);
        w.WriteBoolean("castShadows", CastShadows);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        if (d.Has("model")) SetSource(d.Str("model"));
        Count = Math.Clamp(d.Int("count", Count), 0, 100000);
        if (d.Has("area", out var a))
            Area = a.ValueKind == JsonValueKind.Number ? new Vector2(a.GetSingle()) : d.Vec2("area", Area);
        Circle = d.Flag("circle", Circle);
        Seed = d.Int("seed", Seed);
        if (d.Has("scaleRange"))
        {
            var r = d.Vec2("scaleRange", new Vector2(ScaleMin, ScaleMax));
            ScaleMin = MathF.Min(r.X, r.Y);
            ScaleMax = MathF.Max(r.X, r.Y);
        }
        RandomYaw = d.Flag("randomYaw", RandomYaw);
        OnTerrain = d.Flag("onTerrain", OnTerrain);
        MinHeight = d.Num("minHeight", MinHeight);
        MaxHeight = d.Num("maxHeight", MaxHeight);
        Color = d.Col("color", Color);
        if (d.Has("shading")) Shading = MeshRenderer.ParseShading(d.Str("shading"));
        CullDistance = MathF.Max(d.Num("cullDistance", CullDistance), 1f);
        ClearRadius = MathF.Max(d.Num("clearRadius", ClearRadius), 0f);
        CastShadows = d.Flag("castShadows", CastShadows);
        Enabled = d.Flag("enabled", Enabled);
        BuiltHash = 0;
    }
}

public sealed class InstancedBatcher : IDisposable
{
    readonly ShaderLibrary _shaders;
    readonly RenderPipeline _renderer;
    readonly ChunkStreamer _terrain;
    readonly List<ScatterComponent> _items = new();
    Matrix4x4[] _buffer = new Matrix4x4[1024];
    Material _material;
    bool _materialReady;

    public int VisibleInstances { get; private set; }
    public int TotalInstances { get; private set; }

    public InstancedBatcher(ShaderLibrary shaders, RenderPipeline renderer, ChunkStreamer terrain)
    {
        _shaders = shaders;
        _renderer = renderer;
        _terrain = terrain;
        renderer.AddHook(RenderStage.Instanced, Draw);
        renderer.AddHook(RenderStage.Shadows, DrawShadows);
    }

    public IReadOnlyList<ScatterComponent> Items => _items;

    public void Register(ScatterComponent s)
    {
        if (!_items.Contains(s)) _items.Add(s);
    }

    public void Unregister(ScatterComponent s) => _items.Remove(s);

    void Build(ScatterComponent s, int hash)
    {
        s.BuiltHash = hash;
        if (s.Instances.Length < s.Count)
        {
            s.Instances = new Matrix4x4[s.Count];
            s.Centers = new Vector3[s.Count];
            s.Radii = new float[s.Count];
        }
        var rng = new Random(s.Seed);
        var world = s.Entity.WorldMatrix;
        var asset = s.Asset!;
        var local = MathUtil.TransformBounds(asset.Bounds, asset.BaseTransform);
        var localCenter = (local.Min + local.Max) * 0.5f;
        float localRadius = (local.Max - local.Min).Length() * 0.5f;
        int placed = 0;
        for (int i = 0; i < s.Count; i++)
        {
            Vector2 p;
            if (s.Circle)
            {
                float ang = (float)rng.NextDouble() * MathF.Tau;
                float rad = MathF.Sqrt((float)rng.NextDouble()) * s.Area.X * 0.5f;
                p = new Vector2(MathF.Cos(ang) * rad, MathF.Sin(ang) * rad);
            }
            else p = new Vector2(((float)rng.NextDouble() - 0.5f) * s.Area.X, ((float)rng.NextDouble() - 0.5f) * s.Area.Y);
            float scale = s.ScaleMin + (float)rng.NextDouble() * (s.ScaleMax - s.ScaleMin);
            if (s.ClearRadius > 0 && p.LengthSquared() < s.ClearRadius * s.ClearRadius) continue;
            float yaw = s.RandomYaw ? (float)rng.NextDouble() * MathF.Tau : 0f;
            var pos = Vector3.Transform(new Vector3(p.X, 0, p.Y), world);
            if (s.OnTerrain && _terrain.TryGetHeight(pos.X, pos.Z, out float h)) pos.Y = h;
            if (pos.Y < s.MinHeight || pos.Y > s.MaxHeight) continue;
            var m = asset.BaseTransform * Matrix4x4.CreateScale(scale * MathUtil.MaxScale(world)) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(pos);
            s.Instances[placed] = m;
            s.Centers[placed] = pos + Vector3.Transform(localCenter, Matrix4x4.CreateRotationY(yaw)) * scale;
            s.Radii[placed] = localRadius * scale * MathUtil.MaxScale(world);
            placed++;
        }
        s.Placed = placed;
    }

    bool Refresh(ScatterComponent s, int terrainHash)
    {
        if (!s.Enabled || !s.Entity.ActiveInHierarchy || s.Asset == null || s.Count == 0) return false;
        int hash = s.SettingsHash(terrainHash);
        if (hash != s.BuiltHash) Build(s, hash);
        if (_buffer.Length < s.Placed) _buffer = new Matrix4x4[Math.Max(s.Placed, _buffer.Length * 2)];
        return true;
    }

    unsafe void DrawShadows(RenderContext ctx)
    {
        if (_items.Count == 0) return;
        int terrainHash = _terrain.Active?.Settings.Hash() ?? 0;
        bool instanced = _shaders.ShadowInstancingReady;
        for (int n = 0; n < _items.Count; n++)
        {
            var s = _items[n];
            if (!s.CastShadows || !Refresh(s, terrainHash)) continue;
            int k = 0;
            for (int i = 0; i < s.Placed; i++)
                if (ctx.Frustum.Intersects(s.Centers[i], s.Radii[i])) _buffer[k++] = MathUtil.ToRaylib(s.Instances[i]);
            if (k == 0) continue;
            var model = s.Asset!.Model;
            if (instanced)
            {
                for (int m = 0; m < model.MeshCount; m++) Raylib.DrawMeshInstanced(model.Meshes[m], _shaders.ShadowInstancedMaterial, _buffer, k);
                _renderer.CountDrawCalls(model.MeshCount);
            }
            else
            {
                for (int i = 0; i < k; i++) RenderPipeline.DrawMeshes(model, _shaders.ShadowMaterial, _buffer[i]);
                _renderer.CountDrawCalls(k * model.MeshCount);
            }
        }
    }

    unsafe void Draw(RenderContext ctx)
    {
        VisibleInstances = 0;
        TotalInstances = 0;
        if (_items.Count == 0) return;
        if (!_materialReady)
        {
            _material = Raylib.LoadMaterialDefault();
            _materialReady = true;
        }
        int terrainHash = _terrain.Active?.Settings.Hash() ?? 0;
        var eye = ctx.Camera.Position;

        for (int n = 0; n < _items.Count; n++)
        {
            var s = _items[n];
            if (!Refresh(s, terrainHash)) continue;
            TotalInstances += s.Placed;

            float cull2 = s.CullDistance * s.CullDistance;
            int k = 0;
            for (int i = 0; i < s.Placed; i++)
            {
                if (Vector3.DistanceSquared(eye, s.Centers[i]) > cull2) continue;
                if (_renderer.FrustumCulling && !ctx.Frustum.Intersects(s.Centers[i], s.Radii[i])) continue;
                _buffer[k++] = MathUtil.ToRaylib(s.Instances[i]);
            }
            VisibleInstances += k;
            if (k == 0) continue;

            var model = s.Asset!.Model;
            bool instanced = _shaders.InstancingReady;
            if (instanced) _shaders.SetSurfaceInstanced(s.Shading, Surface.Plain);
            else _shaders.SetSurface(s.Shading, Surface.Plain);
            _material.Shader = instanced ? _shaders.GetInstanced(s.Shading) : _shaders.Get(s.Shading);
            for (int m = 0; m < model.MeshCount; m++)
            {
                var src = model.Materials[model.MeshMaterial[m]].Maps[0].Color;
                _material.Maps[0].Color = new Color((byte)(src.R * s.Color.R / 255), (byte)(src.G * s.Color.G / 255), (byte)(src.B * s.Color.B / 255), (byte)255);
                if (instanced)
                {
                    Raylib.DrawMeshInstanced(model.Meshes[m], _material, _buffer, k);
                    _renderer.CountDrawCalls(1);
                }
                else
                {
                    for (int i = 0; i < k; i++) Raylib.DrawMesh(model.Meshes[m], _material, _buffer[i]);
                    _renderer.CountDrawCalls(k);
                }
            }
        }
    }

    public unsafe void Dispose()
    {
        if (!_materialReady) return;
        Raylib.MemFree(_material.Maps);
        _materialReady = false;
    }
}
