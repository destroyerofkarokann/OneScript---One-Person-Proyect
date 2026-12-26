using System.Numerics;
using System.Text.Json;
using OneScript.Anim;
using OneScript.Core;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Particles;

public sealed class ParticlePreset
{
    public string Name = "custom";
    public int Count = 20;
    public float Rate = 20f;
    public float Lifetime = 0.6f;
    public float LifetimeJitter = 0.3f;
    public float Speed = 4f;
    public float SpeedJitter = 0.5f;
    public float Spread = 180f;
    public Vector3 Direction = Vector3.UnitY;
    public float Gravity = -9.8f;
    public float Drag = 1f;
    public float Size = 0.15f;
    public float EndSize;
    public float Radius;
    public Color Color = Color.White;
    public Color EndColor = new(255, 255, 255, 0);
    public bool Additive;
    public Color[]? Colors;
    public float[]? Sizes;

    public ParticlePreset Clone() => (ParticlePreset)MemberwiseClone();

    public void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        Count = Math.Clamp(d.Int("count", Count), 0, 2000);
        Rate = MathF.Max(d.Num("rate", Rate), 0f);
        Lifetime = Math.Clamp(d.Num("lifetime", Lifetime), 0.02f, 30f);
        LifetimeJitter = Math.Clamp(d.Num("lifetimeJitter", LifetimeJitter), 0f, 1f);
        Speed = d.Num("speed", Speed);
        SpeedJitter = Math.Clamp(d.Num("speedJitter", SpeedJitter), 0f, 1f);
        Spread = Math.Clamp(d.Num("spread", Spread), 0f, 180f);
        if (d.Has("direction")) Direction = SafeDir(d.Vec3("direction", Direction));
        Gravity = d.Num("gravity", Gravity);
        Drag = MathF.Max(d.Num("drag", Drag), 0f);
        Size = MathF.Max(d.Num("size", Size), 0f);
        EndSize = MathF.Max(d.Num("endSize", EndSize), 0f);
        Radius = MathF.Max(d.Num("radius", Radius), 0f);
        Color = d.Col("color", Color);
        EndColor = d.Col("endColor", EndColor);
        Additive = d.Flag("additive", Additive);
        if (d.Has("color") || d.Has("endColor")) Colors = null;
        if (d.Has("size") || d.Has("endSize")) Sizes = null;
        if (d.Has("colors", out var colors)) Colors = ReadColors(colors);
        if (d.Has("sizes", out var sizes)) Sizes = ReadSizes(sizes);
    }

    static Color[]? ReadColors(JsonElement a)
    {
        if (a.ValueKind != JsonValueKind.Array || a.GetArrayLength() is 0 or > 16) throw JsonUtil.Bad("colors", "una lista de 1 a 16 colores \"#RRGGBBAA\"");
        return a.EnumerateArray().Select(c => c.ValueKind == JsonValueKind.String ? JsonUtil.ParseColor(c.GetString()!, "colors") : throw JsonUtil.Bad("colors", "colores \"#RRGGBBAA\"")).ToArray();
    }

    static float[]? ReadSizes(JsonElement a)
    {
        if (a.ValueKind != JsonValueKind.Array || a.GetArrayLength() is 0 or > 16) throw JsonUtil.Bad("sizes", "una lista de 1 a 16 numeros");
        return a.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number ? MathF.Max(v.GetSingle(), 0f) : throw JsonUtil.Bad("sizes", "numeros")).ToArray();
    }

    public void Write(Utf8JsonWriter w)
    {
        w.WriteString("name", Name);
        w.WriteNumber("count", Count);
        w.WriteNumber("rate", Rate);
        w.WriteNumber("lifetime", Lifetime);
        w.WriteNumber("lifetimeJitter", LifetimeJitter);
        w.WriteNumber("speed", Speed);
        w.WriteNumber("speedJitter", SpeedJitter);
        w.WriteNumber("spread", Spread);
        w.WriteVec3("direction", Direction);
        w.WriteNumber("gravity", Gravity);
        w.WriteNumber("drag", Drag);
        w.WriteNumber("size", Size);
        w.WriteNumber("endSize", EndSize);
        w.WriteNumber("radius", Radius);
        w.WriteColor("color", Color);
        w.WriteColor("endColor", EndColor);
        w.WriteBoolean("additive", Additive);
        if (Colors != null)
        {
            w.WriteStartArray("colors");
            foreach (var c in Colors) w.WriteStringValue(JsonUtil.ToHex(c));
            w.WriteEndArray();
        }
        if (Sizes != null)
        {
            w.WriteStartArray("sizes");
            foreach (float s in Sizes) w.WriteNumberValue(s);
            w.WriteEndArray();
        }
    }

    static Vector3 SafeDir(Vector3 v) => v.LengthSquared() > 1e-8f ? Vector3.Normalize(v) : Vector3.UnitY;

    public static IEnumerable<ParticlePreset> Builtins()
    {
        yield return new ParticlePreset { Name = "spark", Count = 18, Lifetime = 0.35f, Speed = 7f, Spread = 70f, Gravity = -14f, Drag = 2f, Size = 0.07f, Color = new(255, 230, 140, 255), EndColor = new(255, 120, 20, 0), Additive = true };
        yield return new ParticlePreset { Name = "hit", Count = 12, Lifetime = 0.25f, Speed = 5f, Spread = 180f, Gravity = 0f, Drag = 6f, Size = 0.18f, EndSize = 0.02f, Color = new(255, 255, 255, 255), EndColor = new(255, 220, 120, 0), Additive = true };
        yield return new ParticlePreset { Name = "dust", Count = 14, Rate = 12f, Lifetime = 0.9f, Speed = 1.2f, Spread = 80f, Gravity = 0.4f, Drag = 2.5f, Size = 0.2f, EndSize = 0.55f, Radius = 0.2f, Color = new(196, 176, 140, 180), EndColor = new(196, 176, 140, 0) };
        yield return new ParticlePreset { Name = "smoke", Count = 10, Rate = 8f, Lifetime = 2.2f, Speed = 1.1f, Spread = 20f, Gravity = 0.6f, Drag = 0.8f, Size = 0.35f, EndSize = 1.3f, Radius = 0.15f, Color = new(90, 90, 96, 170), EndColor = new(140, 140, 150, 0) };
        yield return new ParticlePreset { Name = "fire", Count = 16, Rate = 40f, Lifetime = 0.7f, Speed = 1.6f, Spread = 18f, Gravity = 2.5f, Drag = 1.2f, Size = 0.32f, EndSize = 0.05f, Radius = 0.18f, Color = new(255, 200, 80, 230), EndColor = new(230, 40, 10, 0), Additive = true };
        yield return new ParticlePreset { Name = "explosion", Count = 70, Lifetime = 0.8f, LifetimeJitter = 0.5f, Speed = 9f, Spread = 180f, Gravity = -3f, Drag = 3.5f, Size = 0.45f, EndSize = 0.9f, Radius = 0.3f, Color = new(255, 210, 110, 255), EndColor = new(90, 70, 60, 0), Additive = true };
        yield return new ParticlePreset { Name = "magic", Count = 24, Rate = 30f, Lifetime = 1.1f, Speed = 1.5f, Spread = 180f, Gravity = 1.2f, Drag = 1.5f, Size = 0.12f, EndSize = 0f, Radius = 0.4f, Color = new(150, 120, 255, 255), EndColor = new(80, 220, 255, 0), Additive = true };
        yield return new ParticlePreset { Name = "splash", Count = 30, Lifetime = 0.7f, Speed = 5f, Spread = 35f, Gravity = -16f, Drag = 0.5f, Size = 0.1f, EndSize = 0.04f, Radius = 0.2f, Color = new(200, 230, 255, 230), EndColor = new(120, 180, 255, 0) };
        yield return new ParticlePreset { Name = "aura", Count = 60, Rate = 150f, Lifetime = 0.75f, Speed = 2.6f, SpeedJitter = 0.4f, Spread = 12f, Gravity = 1.5f, Drag = 0.6f, Radius = 0.7f, Additive = true, Size = 0.4f, Sizes = new[] { 0.15f, 0.55f, 0.4f, 0f }, Color = new(255, 236, 150, 210), Colors = new Color[] { new(255, 255, 235, 0), new(255, 236, 150, 210), new(255, 176, 48, 150), new(255, 96, 24, 0) } };
        yield return new ParticlePreset { Name = "energy", Count = 32, Rate = 45f, Lifetime = 0.55f, Speed = 5f, Spread = 180f, Gravity = 0f, Drag = 5f, Radius = 0.25f, Additive = true, Size = 0.22f, Sizes = new[] { 0.05f, 0.24f, 0.02f }, Color = new(140, 230, 255, 255), Colors = new Color[] { new(255, 255, 255, 255), new(140, 230, 255, 255), new(60, 110, 255, 0) } };
    }
}

public sealed class ParticleSystem : IDisposable
{
    struct Particle
    {
        public Vector3 Position, Velocity;
        public float Life, MaxLife, Size0, Size1, Gravity, Drag;
        public Color C0, C1;
        public bool Additive;
        public Color[]? Colors;
        public float[]? Sizes;
    }

    sealed class Stream
    {
        public required ParticlePreset Preset;
        public Entity? Follow;
        public Vector3 Position;
        public Vector3? Direction;
        public float Scale, Rate, Remaining, Accumulated;
        public Color? Color;
    }

    readonly List<Stream> _streams = new();

    public const int MaxStreams = 128;
    public const int Capacity = 8192;

    readonly Particle[] _p = new Particle[Capacity];
    readonly Dictionary<string, ParticlePreset> _presets = new(StringComparer.OrdinalIgnoreCase);
    readonly Random _rng = new(1234);
    Texture2D _dot;
    bool _dotReady;
    int _count;

    public ParticleSystem(EventBus events, RenderPipeline renderer)
    {
        foreach (var p in ParticlePreset.Builtins()) _presets[p.Name] = p;
        _presets["chispa"] = _presets["spark"];
        _presets["polvo"] = _presets["dust"];
        _presets["humo"] = _presets["smoke"];
        _presets["fuego"] = _presets["fire"];
        _presets["magia"] = _presets["magic"];
        _presets["golpe"] = _presets["hit"];
        _presets["energia"] = _presets["energy"];
        renderer.AddHook(RenderStage.Particles, Draw);
        events.Subscribe("anim:particles", OnAnimEvent);
    }

    public int Count => _count;
    public int StreamCount => _streams.Count;

    public void Play(ParticlePreset preset, Vector3 position, Entity? follow, Vector3? direction, float scale, float rate, float duration, Color? color = null)
    {
        if (_streams.Count >= MaxStreams) throw new InvalidOperationException($"Hay {MaxStreams} emisiones activas: usa particles op:clear");
        _streams.Add(new Stream { Preset = preset, Position = position, Follow = follow, Direction = direction, Scale = scale, Rate = rate, Remaining = duration, Color = color });
    }

    void UpdateStreams(float dt)
    {
        for (int i = _streams.Count - 1; i >= 0; i--)
        {
            var s = _streams[i];
            if (s.Follow is { IsDestroyed: true })
            {
                _streams.RemoveAt(i);
                continue;
            }
            s.Accumulated += s.Rate * MathF.Min(dt, s.Remaining);
            int n = (int)s.Accumulated;
            s.Accumulated -= n;
            var position = s.Follow != null ? Vector3.Transform(s.Position, s.Follow.WorldMatrix) : s.Position;
            if (n > 0) Emit(s.Preset, position, s.Direction, s.Scale, n, s.Color);
            s.Remaining -= dt;
            if (s.Remaining <= 0) _streams.RemoveAt(i);
        }
    }
    public bool Enabled = true;
    public IEnumerable<ParticlePreset> Presets => _presets.Values.Distinct();

    public ParticlePreset? Find(string name) => _presets.TryGetValue(name, out var p) ? p : null;

    public ParticlePreset Require(string name) => Find(name) ?? throw new KeyNotFoundException($"No existe el preset de particulas '{name}' (hay: {string.Join(", ", _presets.Keys)})");

    public ParticlePreset Define(string name, JsonElement data)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Falta 'name' del preset");
        var baseName = data.Str("base");
        var p = baseName.Length > 0 ? Require(baseName).Clone() : (Find(name)?.Clone() ?? new ParticlePreset());
        p.Name = name;
        p.Read(data);
        _presets[name] = p;
        return p;
    }

    void OnAnimEvent(object? payload)
    {
        if (payload is not AnimEventArgs a) return;
        var e = a.Entity;
        string preset = a.Event.Name.Length > 0 ? a.Event.Name : "spark";
        var offset = new Vector3(0, 1f, 0.6f);
        if (a.Event.Payload is { } j && j.ValueKind == JsonValueKind.Object) offset = j.Vec3("offset", offset);
        var pos = Vector3.Transform(offset, e.WorldMatrix);
        if (Find(preset) == null)
        {
            Log.Warn($"Evento de particulas con preset desconocido '{preset}'");
            return;
        }
        Burst(preset, pos, e.Forward, a.Event.Intensity > 0 ? a.Event.Intensity : 1f);
    }

    public int Burst(string preset, Vector3 position, Vector3? direction = null, float scale = 1f, int count = -1, Color? color = null) =>
        Emit(Require(preset), position, direction, scale, count < 0 ? Require(preset).Count : count, color);

    public int Emit(ParticlePreset p, Vector3 position, Vector3? direction, float scale, int count, Color? color = null)
    {
        if (!Enabled) return 0;
        var dir = direction is { } d && d.LengthSquared() > 1e-8f ? Vector3.Normalize(d) : p.Direction;
        float cosSpread = MathF.Cos(p.Spread * MathUtil.Deg2Rad);
        int emitted = 0;
        for (int i = 0; i < count && _count < Capacity; i++)
        {
            var v = RandomCone(dir, cosSpread);
            float speed = p.Speed * (1f + (Rand() * 2f - 1f) * p.SpeedJitter) * scale;
            var spawn = position;
            if (p.Radius > 0) spawn += RandomCone(Vector3.UnitY, -1f) * (p.Radius * MathF.Cbrt(Rand()) * scale);
            float life = p.Lifetime * (1f + (Rand() * 2f - 1f) * p.LifetimeJitter);
            ref var q = ref _p[_count++];
            q.Position = spawn;
            q.Velocity = v * speed;
            q.Life = life;
            q.MaxLife = life;
            q.Size0 = p.Size * scale;
            q.Size1 = p.EndSize * scale;
            q.Gravity = p.Gravity;
            q.Drag = p.Drag;
            q.C0 = color ?? p.Color;
            q.C1 = color is { } c ? new Color(c.R, c.G, c.B, p.EndColor.A) : p.EndColor;
            q.Additive = p.Additive;
            q.Colors = color == null ? p.Colors : null;
            q.Sizes = p.Sizes;
            if (p.Sizes != null) q.Size0 = scale;
            emitted++;
        }
        return emitted;
    }

    float Rand() => (float)_rng.NextDouble();

    Vector3 RandomCone(Vector3 axis, float cosMax)
    {
        float z = cosMax + (1f - cosMax) * Rand();
        float phi = Rand() * MathF.Tau;
        float r = MathF.Sqrt(MathF.Max(0f, 1f - z * z));
        var local = new Vector3(r * MathF.Cos(phi), r * MathF.Sin(phi), z);
        var up = MathF.Abs(axis.Y) < 0.99f ? Vector3.UnitY : Vector3.UnitX;
        var t = Vector3.Normalize(Vector3.Cross(up, axis));
        var b = Vector3.Cross(axis, t);
        return t * local.X + b * local.Y + axis * local.Z;
    }

    public void Update(float dt)
    {
        if (dt <= 0) return;
        UpdateStreams(dt);
        for (int i = 0; i < _count;)
        {
            ref var q = ref _p[i];
            q.Life -= dt;
            if (q.Life <= 0)
            {
                _p[i] = _p[--_count];
                continue;
            }
            q.Velocity.Y += q.Gravity * dt;
            if (q.Drag > 0) q.Velocity *= 1f / (1f + q.Drag * dt);
            q.Position += q.Velocity * dt;
            i++;
        }
    }

    public void Clear()
    {
        _count = 0;
        _streams.Clear();
    }

    static float At(float[] stops, float t)
    {
        float x = t * (stops.Length - 1);
        int i = Math.Min((int)x, stops.Length - 1);
        return i + 1 < stops.Length ? stops[i] + (stops[i + 1] - stops[i]) * (x - i) : stops[i];
    }

    static Color At(Color[] stops, float t)
    {
        float x = t * (stops.Length - 1);
        int i = Math.Min((int)x, stops.Length - 1);
        if (i + 1 >= stops.Length) return stops[i];
        Color a = stops[i], b = stops[i + 1];
        return new Color(Lerp(a.R, b.R, x - i), Lerp(a.G, b.G, x - i), Lerp(a.B, b.B, x - i), Lerp(a.A, b.A, x - i));
    }

    void EnsureDot()
    {
        if (_dotReady) return;
        var img = Raylib.GenImageGradientRadial(32, 32, 0.35f, Color.White, new Color(255, 255, 255, 0));
        _dot = Raylib.LoadTextureFromImage(img);
        Raylib.UnloadImage(img);
        Raylib.SetTextureFilter(_dot, TextureFilter.Bilinear);
        _dotReady = true;
    }

    void Draw(RenderContext ctx)
    {
        if (_count == 0) return;
        EnsureDot();
        var cam = ctx.Camera;
        var fwd = cam.Target - cam.Position;
        fwd = fwd.LengthSquared() > 1e-8f ? Vector3.Normalize(fwd) : Vector3.UnitZ;
        var right = Vector3.Cross(fwd, cam.Up.LengthSquared() > 1e-6f ? cam.Up : Vector3.UnitY);
        right = right.LengthSquared() > 1e-8f ? Vector3.Normalize(right) : Vector3.UnitX;
        var up = Vector3.Cross(right, fwd);

        Rlgl.DrawRenderBatchActive();
        Rlgl.DisableDepthMask();
        DrawPass(false, right, up);
        Raylib.BeginBlendMode(BlendMode.Additive);
        DrawPass(true, right, up);
        Raylib.EndBlendMode();
        Rlgl.DrawRenderBatchActive();
        Rlgl.EnableDepthMask();
    }

    void DrawPass(bool additive, Vector3 right, Vector3 up)
    {
        int inBatch = 0;
        Rlgl.SetTexture(_dot.Id);
        Rlgl.Begin(DrawMode.Quads);
        for (int i = 0; i < _count; i++)
        {
            ref var q = ref _p[i];
            if (q.Additive != additive) continue;
            float t = 1f - q.Life / q.MaxLife;
            float s = (q.Sizes != null ? At(q.Sizes, t) * q.Size0 : q.Size0 + (q.Size1 - q.Size0) * t) * 0.5f;
            if (s <= 0) continue;
            if (q.Colors != null)
            {
                var c = At(q.Colors, t);
                Rlgl.Color4ub(c.R, c.G, c.B, c.A);
            }
            else Rlgl.Color4ub(Lerp(q.C0.R, q.C1.R, t), Lerp(q.C0.G, q.C1.G, t), Lerp(q.C0.B, q.C1.B, t), Lerp(q.C0.A, q.C1.A, t));
            var r = right * s;
            var u = up * s;
            var p = q.Position;
            Rlgl.TexCoord2f(0, 0); Rlgl.Vertex3f(p.X - r.X + u.X, p.Y - r.Y + u.Y, p.Z - r.Z + u.Z);
            Rlgl.TexCoord2f(0, 1); Rlgl.Vertex3f(p.X - r.X - u.X, p.Y - r.Y - u.Y, p.Z - r.Z - u.Z);
            Rlgl.TexCoord2f(1, 1); Rlgl.Vertex3f(p.X + r.X - u.X, p.Y + r.Y - u.Y, p.Z + r.Z - u.Z);
            Rlgl.TexCoord2f(1, 0); Rlgl.Vertex3f(p.X + r.X + u.X, p.Y + r.Y + u.Y, p.Z + r.Z + u.Z);
            if (++inBatch == 1000)
            {
                Rlgl.End();
                Rlgl.DrawRenderBatchActive();
                Rlgl.Begin(DrawMode.Quads);
                inBatch = 0;
            }
        }
        Rlgl.End();
        Rlgl.SetTexture(0);
        Rlgl.DrawRenderBatchActive();
    }

    static byte Lerp(byte a, byte b, float t) => (byte)(a + (b - a) * t);

    public void Dispose()
    {
        if (_dotReady) Raylib.UnloadTexture(_dot);
        _dotReady = false;
        _count = 0;
    }
}

public sealed class ParticleEmitter : Component
{
    public override string TypeName => "ParticleEmitter";

    public string Preset = "fire";
    public float Rate = -1f;
    public bool Playing = true;
    public bool BurstOnStart;
    public Vector3 Offset;
    public float Scale = 1f;
    float _accum;
    bool _burstDone;

    protected internal override bool RunInEditMode => true;

    protected internal override void OnStart()
    {
        _burstDone = false;
        _accum = 0;
    }

    protected internal override void OnUpdate(float dt)
    {
        var ps = Entity.Scene.Engine?.Particles;
        if (ps == null || ps.Find(Preset) is not { } p) return;
        var pos = Vector3.Transform(Offset, Entity.WorldMatrix);
        if (BurstOnStart && !_burstDone)
        {
            _burstDone = true;
            ps.Emit(p, pos, Entity.Up, Scale, p.Count);
        }
        if (!Playing) return;
        float rate = Rate >= 0 ? Rate : p.Rate;
        _accum += rate * dt;
        int n = (int)_accum;
        if (n <= 0) return;
        _accum -= n;
        ps.Emit(p, pos, Entity.Up, Scale, n);
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("preset", Preset);
        w.WriteNumber("rate", Rate);
        w.WriteBoolean("playing", Playing);
        w.WriteBoolean("burstOnStart", BurstOnStart);
        w.WriteVec3("offset", Offset);
        w.WriteNumber("scale", Scale);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        Preset = d.Str("preset", Preset);
        Rate = d.Num("rate", Rate);
        Playing = d.Flag("playing", Playing);
        BurstOnStart = d.Flag("burstOnStart", BurstOnStart);
        Offset = d.Vec3("offset", Offset);
        Scale = MathF.Max(d.Num("scale", Scale), 0.01f);
        Enabled = d.Flag("enabled", Enabled);
        _burstDone = false;
    }
}
