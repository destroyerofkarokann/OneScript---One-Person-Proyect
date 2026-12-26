using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using OneScript.Graphics;
using OneScript.Physics;
using Raylib_cs;

namespace OneScript.World;

public sealed class TerrainSettings
{
    public int Seed = 1;
    public float ChunkSize = 32f;
    public int Resolution = 32;
    public float Height = 14f;
    public float BaseHeight;
    public float Scale = 0.018f;
    public int Octaves = 4;
    public float Persistence = 0.5f;
    public float Lacunarity = 2f;
    public float Sharpness = 1.6f;
    public int ViewDistance = 4;
    public Shading Shading = Shading.Cel;
    public Color Sand = new(214, 196, 140, 255);
    public Color Grass = new(96, 160, 72, 255);
    public Color Rock = new(122, 112, 104, 255);
    public Color Snow = new(240, 244, 250, 255);
    public float SandLevel = 0.22f;
    public float GrassLevel = 0.58f;
    public float RockLevel = 0.8f;

    public TerrainSettings Clone() => (TerrainSettings)MemberwiseClone();

    public int Hash()
    {
        var h = new HashCode();
        h.Add(Seed); h.Add(ChunkSize); h.Add(Resolution); h.Add(Height); h.Add(BaseHeight); h.Add(Scale);
        h.Add(Octaves); h.Add(Persistence); h.Add(Lacunarity); h.Add(Sharpness);
        h.Add(Sand.GetHashCode()); h.Add(Grass.GetHashCode()); h.Add(Rock.GetHashCode()); h.Add(Snow.GetHashCode());
        h.Add(SandLevel); h.Add(GrassLevel); h.Add(RockLevel);
        return h.ToHashCode();
    }

    public void Write(Utf8JsonWriter w)
    {
        w.WriteNumber("seed", Seed);
        w.WriteNumber("chunkSize", ChunkSize);
        w.WriteNumber("resolution", Resolution);
        w.WriteNumber("height", Height);
        w.WriteNumber("baseHeight", BaseHeight);
        w.WriteNumber("scale", Scale);
        w.WriteNumber("octaves", Octaves);
        w.WriteNumber("persistence", Persistence);
        w.WriteNumber("lacunarity", Lacunarity);
        w.WriteNumber("sharpness", Sharpness);
        w.WriteNumber("viewDistance", ViewDistance);
        w.WriteString("shading", Shading.ToString().ToLowerInvariant());
        w.WriteStartObject("colors");
        w.WriteColor("sand", Sand);
        w.WriteColor("grass", Grass);
        w.WriteColor("rock", Rock);
        w.WriteColor("snow", Snow);
        w.WriteEndObject();
        w.WriteStartObject("levels");
        w.WriteNumber("sand", SandLevel);
        w.WriteNumber("grass", GrassLevel);
        w.WriteNumber("rock", RockLevel);
        w.WriteEndObject();
    }

    public void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        Seed = d.Int("seed", Seed);
        ChunkSize = Math.Clamp(d.Num("chunkSize", ChunkSize), 4f, 512f);
        Resolution = Math.Clamp(d.Int("resolution", Resolution), 4, 128);
        Height = d.Num("height", Height);
        BaseHeight = d.Num("baseHeight", BaseHeight);
        Scale = Math.Clamp(d.Num("scale", Scale), 1e-4f, 10f);
        Octaves = Math.Clamp(d.Int("octaves", Octaves), 1, 8);
        Persistence = Math.Clamp(d.Num("persistence", Persistence), 0.05f, 1f);
        Lacunarity = Math.Clamp(d.Num("lacunarity", Lacunarity), 1f, 4f);
        Sharpness = Math.Clamp(d.Num("sharpness", Sharpness), 0.2f, 5f);
        ViewDistance = Math.Clamp(d.Int("viewDistance", ViewDistance), 1, 16);
        if (d.Has("shading")) Shading = MeshRenderer.ParseShading(d.Str("shading"));
        if (d.Has("colors", out var c))
        {
            Sand = c.Col("sand", Sand);
            Grass = c.Col("grass", Grass);
            Rock = c.Col("rock", Rock);
            Snow = c.Col("snow", Snow);
        }
        if (d.Has("levels", out var l))
        {
            SandLevel = l.Num("sand", SandLevel);
            GrassLevel = l.Num("grass", GrassLevel);
            RockLevel = l.Num("rock", RockLevel);
        }
    }
}

public sealed class ChunkData
{
    public int X, Z, SettingsHash;
    public Vector3[] Positions = Array.Empty<Vector3>();
    public Vector3[] Normals = Array.Empty<Vector3>();
    public Color[] Colors = Array.Empty<Color>();
    public ushort[] Indices = Array.Empty<ushort>();
    public BoundingBox Bounds;
}

public static class TerrainBuilder
{
    static float Hash(int seed, int x, int z)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + z * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777215f;
        }
    }

    static float Value(int seed, float x, float z)
    {
        int x0 = (int)MathF.Floor(x), z0 = (int)MathF.Floor(z);
        float fx = x - x0, fz = z - z0;
        float u = fx * fx * (3 - 2 * fx), v = fz * fz * (3 - 2 * fz);
        float a = Hash(seed, x0, z0), b = Hash(seed, x0 + 1, z0);
        float c = Hash(seed, x0, z0 + 1), d = Hash(seed, x0 + 1, z0 + 1);
        return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
    }

    public static float Normalized(TerrainSettings s, float x, float z)
    {
        float amp = 1f, freq = s.Scale, sum = 0f, norm = 0f;
        for (int o = 0; o < s.Octaves; o++)
        {
            sum += Value(s.Seed + o * 31, x * freq, z * freq) * amp;
            norm += amp;
            amp *= s.Persistence;
            freq *= s.Lacunarity;
        }
        return MathF.Pow(Math.Clamp(sum / norm, 0f, 1f), s.Sharpness);
    }

    public static float HeightAt(TerrainSettings s, float x, float z) => s.BaseHeight + Normalized(s, x, z) * s.Height;

    public static ChunkData BuildChunk(TerrainSettings s, int cx, int cz, int hash)
    {
        int res = s.Resolution, side = res + 1;
        float step = s.ChunkSize / res;
        float ox = cx * s.ChunkSize, oz = cz * s.ChunkSize;
        var data = new ChunkData
        {
            X = cx,
            Z = cz,
            SettingsHash = hash,
            Positions = new Vector3[side * side],
            Normals = new Vector3[side * side],
            Colors = new Color[side * side],
            Indices = new ushort[res * res * 6]
        };
        float minY = float.MaxValue, maxY = float.MinValue;
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            float wx = ox + x * step, wz = oz + z * step;
            float n = Normalized(s, wx, wz);
            float h = s.BaseHeight + n * s.Height;
            float hl = HeightAt(s, wx - step, wz), hr = HeightAt(s, wx + step, wz);
            float hd = HeightAt(s, wx, wz - step), hu = HeightAt(s, wx, wz + step);
            var normal = Vector3.Normalize(new Vector3(hl - hr, 2f * step, hd - hu));
            int i = z * side + x;
            data.Positions[i] = new Vector3(x * step, h, z * step);
            data.Normals[i] = normal;
            data.Colors[i] = Shade(s, n, normal.Y, Hash(s.Seed ^ 0x5bd1, (int)wx * 7, (int)wz * 13));
            minY = MathF.Min(minY, h);
            maxY = MathF.Max(maxY, h);
        }
        int k = 0;
        for (int z = 0; z < res; z++)
        for (int x = 0; x < res; x++)
        {
            ushort a = (ushort)(z * side + x), b = (ushort)(a + 1), c = (ushort)(a + side), d = (ushort)(c + 1);
            data.Indices[k++] = a; data.Indices[k++] = c; data.Indices[k++] = b;
            data.Indices[k++] = b; data.Indices[k++] = c; data.Indices[k++] = d;
        }
        data.Bounds = new BoundingBox(new Vector3(0, minY, 0), new Vector3(s.ChunkSize, maxY, s.ChunkSize));
        return data;
    }

    static Color Shade(TerrainSettings s, float n, float up, float jitter)
    {
        Color c = n < s.SandLevel ? s.Sand : n < s.GrassLevel ? s.Grass : n < s.RockLevel ? s.Rock : s.Snow;
        if (up < 0.72f && n >= s.SandLevel && n < s.RockLevel) c = s.Rock;
        float f = 0.93f + jitter * 0.14f;
        return new Color((byte)Math.Clamp(c.R * f, 0, 255), (byte)Math.Clamp(c.G * f, 0, 255), (byte)Math.Clamp(c.B * f, 0, 255), (byte)255);
    }
}

public sealed class TerrainComponent : Component
{
    public override string TypeName => "Terrain";

    public TerrainSettings Settings = new();

    protected internal override void OnAttach() => Entity.Scene.Engine?.Terrain.Register(this);

    protected internal override void OnDetach() => Entity.Scene.Engine?.Terrain.Unregister(this);

    public float HeightAt(float x, float z)
    {
        var o = Entity.WorldPosition;
        return o.Y + TerrainBuilder.HeightAt(Settings, x - o.X, z - o.Z);
    }

    public override void Write(Utf8JsonWriter w) => Settings.Write(w);

    public override void Read(JsonElement d)
    {
        Settings.Read(d);
        if (d.ValueKind == JsonValueKind.Object) Enabled = d.Flag("enabled", Enabled);
    }
}

public sealed class ChunkStreamer : IHeightProvider
{
    sealed class Chunk
    {
        public int X, Z;
        public Model Model;
        public BoundingBox Bounds;
    }

    readonly ShaderLibrary _shaders;
    readonly RenderPipeline _renderer;
    readonly Dictionary<long, Chunk> _chunks = new();
    readonly HashSet<long> _pending = new();
    readonly ConcurrentQueue<ChunkData> _ready = new();
    readonly List<long> _remove = new();
    readonly List<TerrainComponent> _terrains = new();
    int _hash;
    float _idle;

    public int UploadsPerFrame = 2;
    public int MaxPending = 4;

    public ChunkStreamer(ShaderLibrary shaders, RenderPipeline renderer)
    {
        _shaders = shaders;
        _renderer = renderer;
        renderer.AddHook(RenderStage.Opaque, Draw);
        renderer.AddHook(RenderStage.Shadows, DrawShadows);
    }

    public TerrainComponent? Active
    {
        get
        {
            for (int i = 0; i < _terrains.Count; i++)
                if (_terrains[i].Enabled && _terrains[i].Entity.ActiveInHierarchy) return _terrains[i];
            return null;
        }
    }

    public int LoadedChunks => _chunks.Count;
    public int PendingChunks => _pending.Count;

    public void Register(TerrainComponent t)
    {
        if (!_terrains.Contains(t)) _terrains.Add(t);
    }

    public void Unregister(TerrainComponent t) => _terrains.Remove(t);

    public bool TryGetHeight(float x, float z, out float height)
    {
        var t = Active;
        if (t == null)
        {
            height = 0;
            return false;
        }
        height = t.HeightAt(x, z);
        return true;
    }

    static long Key(int x, int z) => ((long)x << 32) | (uint)z;

    public void Update(Vector3 eye, float dt)
    {
        var t = Active;
        if (t == null)
        {
            if (_chunks.Count > 0 && (_idle += dt) > 1f) UnloadAll();
            return;
        }
        _idle = 0;
        var s = t.Settings;
        int hash = s.Hash();
        if (hash != _hash)
        {
            UnloadAll();
            _hash = hash;
        }

        var origin = t.Entity.WorldPosition;
        int ccx = (int)MathF.Floor((eye.X - origin.X) / s.ChunkSize);
        int ccz = (int)MathF.Floor((eye.Z - origin.Z) / s.ChunkSize);
        int r = s.ViewDistance;

        for (int uploads = 0; uploads < UploadsPerFrame && _ready.TryDequeue(out var data);)
        {
            long key = Key(data.X, data.Z);
            _pending.Remove(key);
            if (data.SettingsHash != _hash || Math.Abs(data.X - ccx) > r + 1 || Math.Abs(data.Z - ccz) > r + 1 || _chunks.ContainsKey(key)) continue;
            _chunks[key] = Upload(data);
            uploads++;
        }

        for (int ring = 0; ring <= r && _pending.Count < MaxPending; ring++)
        for (int dz = -ring; dz <= ring && _pending.Count < MaxPending; dz++)
        for (int dx = -ring; dx <= ring && _pending.Count < MaxPending; dx++)
        {
            if (Math.Abs(dx) != ring && Math.Abs(dz) != ring) continue;
            if (dx * dx + dz * dz > (r + 0.5f) * (r + 0.5f)) continue;
            int cx = ccx + dx, cz = ccz + dz;
            long key = Key(cx, cz);
            if (_chunks.ContainsKey(key) || !_pending.Add(key)) continue;
            Request(s, cx, cz, hash);
        }

        _remove.Clear();
        foreach (var (key, c) in _chunks)
            if (Math.Abs(c.X - ccx) > r + 1 || Math.Abs(c.Z - ccz) > r + 1) _remove.Add(key);
        for (int i = 0; i < _remove.Count; i++)
        {
            Raylib.UnloadModel(_chunks[_remove[i]].Model);
            _chunks.Remove(_remove[i]);
        }
    }

    void Request(TerrainSettings s, int cx, int cz, int hash)
    {
        var copy = s.Clone();
        Task.Run(() =>
        {
            try { _ready.Enqueue(TerrainBuilder.BuildChunk(copy, cx, cz, hash)); }
            catch (Exception ex)
            {
                Log.Exception("Chunk de terreno", ex);
                _ready.Enqueue(new ChunkData { X = cx, Z = cz, SettingsHash = int.MinValue });
            }
        });
    }

    unsafe Chunk Upload(ChunkData d)
    {
        int n = d.Positions.Length;
        var mesh = new Raylib_cs.Mesh { VertexCount = n, TriangleCount = d.Indices.Length / 3 };
        mesh.Vertices = (float*)Raylib.MemAlloc((uint)(n * 3 * sizeof(float)));
        mesh.Normals = (float*)Raylib.MemAlloc((uint)(n * 3 * sizeof(float)));
        mesh.TexCoords = (float*)Raylib.MemAlloc((uint)(n * 2 * sizeof(float)));
        mesh.Colors = (byte*)Raylib.MemAlloc((uint)(n * 4));
        mesh.Indices = (ushort*)Raylib.MemAlloc((uint)(d.Indices.Length * sizeof(ushort)));
        for (int i = 0; i < n; i++)
        {
            ((Vector3*)mesh.Vertices)[i] = d.Positions[i];
            ((Vector3*)mesh.Normals)[i] = d.Normals[i];
            ((Vector2*)mesh.TexCoords)[i] = Vector2.Zero;
            ((Color*)mesh.Colors)[i] = d.Colors[i];
        }
        for (int i = 0; i < d.Indices.Length; i++) mesh.Indices[i] = d.Indices[i];
        Raylib.UploadMesh(ref mesh, false);
        return new Chunk { X = d.X, Z = d.Z, Model = Raylib.LoadModelFromMesh(mesh), Bounds = d.Bounds };
    }

    void DrawShadows(RenderContext ctx)
    {
        var t = Active;
        if (t == null || _chunks.Count == 0) return;
        var origin = t.Entity.WorldPosition;
        foreach (var c in _chunks.Values)
        {
            var offset = origin + new Vector3(c.X * t.Settings.ChunkSize, 0, c.Z * t.Settings.ChunkSize);
            if (!ctx.Frustum.Intersects(new BoundingBox(c.Bounds.Min + offset, c.Bounds.Max + offset))) continue;
            RenderPipeline.DrawMeshes(c.Model, _shaders.ShadowMaterial, MathUtil.ToRaylib(Matrix4x4.CreateTranslation(offset)));
            _renderer.CountDrawCalls(1);
        }
    }

    void Draw(RenderContext ctx)
    {
        var t = Active;
        if (t == null || _chunks.Count == 0) return;
        var s = t.Settings;
        var origin = t.Entity.WorldPosition;
        var shader = _shaders.Get(s.Shading);
        _shaders.SetSurface(s.Shading, Surface.Plain);
        foreach (var c in _chunks.Values)
        {
            var offset = origin + new Vector3(c.X * s.ChunkSize, 0, c.Z * s.ChunkSize);
            var b = new BoundingBox(c.Bounds.Min + offset, c.Bounds.Max + offset);
            if (_renderer.FrustumCulling && !ctx.Frustum.Intersects(b)) continue;
            var model = c.Model;
            model.Transform = MathUtil.ToRaylib(Matrix4x4.CreateTranslation(offset));
            ShaderLibrary.Assign(model, shader);
            Raylib.DrawModel(model, Vector3.Zero, 1f, Color.White);
            _renderer.CountDrawCalls(1);
        }
    }

    public void UnloadAll()
    {
        foreach (var c in _chunks.Values) Raylib.UnloadModel(c.Model);
        _chunks.Clear();
        _pending.Clear();
        while (_ready.TryDequeue(out _)) { }
        _idle = 0;
    }
}
