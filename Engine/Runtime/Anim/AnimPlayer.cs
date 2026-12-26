using System.Numerics;
using System.Text.Json;
using OneScript.Core;

namespace OneScript.Anim;

public sealed class AnimEventArgs
{
    public Entity Entity = null!;
    public AnimEvent Event = null!;
    public string Clip = "";
}

public sealed class AnimLibrary
{
    readonly ProjectPaths _paths;
    readonly Dictionary<string, (AnimClip Clip, DateTime Stamp)> _files = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, AnimClip> _inline = new(StringComparer.OrdinalIgnoreCase);

    public AnimLibrary(ProjectPaths paths) => _paths = paths;

    public string PathFor(string nameOrPath)
    {
        string rel = nameOrPath.EndsWith(".anim.json", StringComparison.OrdinalIgnoreCase)
            ? nameOrPath
            : $"Anims/{ProjectPaths.SafeName(nameOrPath)}.anim.json";
        return _paths.Resolve(rel, ".anim.json");
    }

    public AnimClip Get(string nameOrPath)
    {
        if (_inline.TryGetValue(nameOrPath, out var inline)) return inline;
        string full = PathFor(nameOrPath);
        if (!File.Exists(full)) throw new FileNotFoundException($"No existe el clip '{nameOrPath}' ({_paths.Relative(full)})");
        var stamp = File.GetLastWriteTimeUtc(full);
        if (_files.TryGetValue(full, out var cached) && cached.Stamp == stamp) return cached.Clip;
        using var doc = JsonDocument.Parse(File.ReadAllText(full), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var clip = AnimClip.Parse(doc.RootElement, Path.GetFileName(full).Replace(".anim.json", "", StringComparison.OrdinalIgnoreCase));
        _files[full] = (clip, stamp);
        return clip;
    }

    public AnimClip Register(JsonElement json, string fallbackName = "inline")
    {
        var clip = AnimClip.Parse(json, fallbackName);
        _inline[clip.Name] = clip;
        return clip;
    }

    public string Save(string name, JsonElement json)
    {
        AnimClip.Parse(json, name);
        string full = PathFor(name);
        string text = JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true });
        SceneManager.WriteAtomic(full, text);
        _files.Remove(full);
        _inline.Remove(name);
        return full;
    }

    public string[] List() =>
        Directory.Exists(_paths.Anims)
            ? Directory.GetFiles(_paths.Anims, "*.anim.json").Select(f => Path.GetFileName(f).Replace(".anim.json", "")).Order().ToArray()
            : Array.Empty<string>();

    public IEnumerable<string> InlineNames => _inline.Keys;
}

public sealed class AnimPlayer : Component
{
    public override string TypeName => "Animator";
    protected internal override bool RunInEditMode => true;

    public string Autoplay = "";
    public bool AutoplayLoop = true;
    public bool Procedural = true;
    public float Breath = 1f;
    public float Swing = 1f;
    public float RunSpeed = 6f;
    public float PlaybackSpeed = 1f;
    public float? SpeedOverride;

    readonly Quaternion[] _procRot = new Quaternion[RigLayout.BoneCount];
    readonly Vector3[] _procPos = new Vector3[RigLayout.BoneCount];
    readonly AnimEventArgs _args = new();

    float _time, _clipSpeed = 1f, _weight, _fadeIn = 0.08f, _fadeOut = 0.12f, _frozen;
    float _speed, _walk, _breath, _walkAmount;
    bool _loop, _stopping, _hasLast, _autoplayed;
    int _nextEvent;
    Vector3 _lastPos;

    public AnimClip? Clip { get; private set; }
    public float Time => _time;
    public float Weight => _weight;
    public float MeasuredSpeed => _speed;
    public string Current => Clip?.Name ?? (_walkAmount > 0.05f ? "walk" : "idle");

    public void Play(AnimClip clip, bool? loop = null, float fade = 0.08f, float speed = 1f)
    {
        bool wasPlaying = Clip != null && !_stopping;
        Clip = clip;
        _time = 0;
        _loop = loop ?? clip.Loop;
        _clipSpeed = MathF.Max(0.01f, speed) * clip.Speed;
        _fadeIn = MathF.Max(fade, 0f);
        if (_fadeIn <= 0) _weight = 1f;
        else if (!wasPlaying) _weight = 0f;
        _stopping = false;
        _nextEvent = 0;
    }

    public void Stop(float fade = 0.12f)
    {
        if (Clip == null) return;
        if (fade <= 0)
        {
            Clip = null;
            _weight = 0;
            _stopping = false;
            return;
        }
        _stopping = true;
        _fadeOut = fade;
    }

    public void Freeze(float seconds) => _frozen = MathF.Max(_frozen, seconds);

    protected internal override void OnUpdate(float dt)
    {
        var rig = Entity.GetComponent<UniversalRig>();
        if (rig == null || !rig.Enabled || !rig.TryGetBones(out var bones)) return;

        if (!_autoplayed)
        {
            _autoplayed = true;
            if (Autoplay.Length > 0 && Entity.Scene.Engine is { } engine)
            {
                try { Play(engine.Anims.Get(Autoplay), AutoplayLoop); }
                catch (Exception ex) { Log.Warn($"{Entity.Name}: autoplay '{Autoplay}' fallo ({ex.Message})"); }
            }
        }

        if (dt <= 0) return;
        if (_frozen > 0)
        {
            _frozen -= dt;
            return;
        }

        var pos = Entity.WorldPosition;
        if (_hasLast)
        {
            var v = (pos - _lastPos) / dt;
            v.Y = 0;
            _speed += (v.Length() - _speed) * MathUtil.Damp(10f, dt);
        }
        _lastPos = pos;
        _hasLast = true;

        UpdateProcedural(dt);
        UpdateClip(dt * PlaybackSpeed);

        for (int i = 0; i < RigLayout.BoneCount; i++)
        {
            var rot = Procedural ? _procRot[i] : Quaternion.Identity;
            var off = Procedural ? _procPos[i] : Vector3.Zero;
            if (Clip?.Tracks[i] is { } track && _weight > 0)
            {
                AnimClip.Sample(track, _time, out var crot, out var cpos);
                rot = Quaternion.Slerp(rot, crot, _weight);
                if (track.HasPosition) off = Vector3.Lerp(off, cpos, _weight);
            }
            var bone = bones[i]!;
            bone.Rotation = rot;
            bone.Position = RigLayout.Pivot[i] + off;
        }
    }

    void UpdateProcedural(float dt)
    {
        float spd = SpeedOverride ?? _speed;
        float k = Math.Clamp(spd / MathF.Max(RunSpeed, 0.01f), 0f, 1f);
        _walkAmount += (k - _walkAmount) * MathUtil.Damp(8f, dt);
        _breath += dt * 2.2f;
        _walk += dt * (5f + 7f * _walkAmount);

        float breathe = MathF.Sin(_breath) * Breath;
        float swing = MathF.Sin(_walk) * 45f * _walkAmount * Swing;
        float bob = MathF.Abs(MathF.Sin(_walk)) * 0.05f * _walkAmount;

        _procRot[0] = MathUtil.FromEuler(new Vector3(breathe * 1.2f + _walkAmount * 6f, 0, 0));
        _procPos[0] = new Vector3(0, breathe * 0.012f + bob, 0);
        _procRot[1] = MathUtil.FromEuler(new Vector3(-breathe * 0.8f - _walkAmount * 4f, 0, 0));
        _procPos[1] = Vector3.Zero;
        _procRot[2] = MathUtil.FromEuler(new Vector3(swing, 0, 5f + breathe * 1.5f));
        _procPos[2] = Vector3.Zero;
        _procRot[3] = MathUtil.FromEuler(new Vector3(-swing, 0, -5f - breathe * 1.5f));
        _procPos[3] = Vector3.Zero;
        _procRot[4] = MathUtil.FromEuler(new Vector3(-swing, 0, 0));
        _procPos[4] = Vector3.Zero;
        _procRot[5] = MathUtil.FromEuler(new Vector3(swing, 0, 0));
        _procPos[5] = Vector3.Zero;
    }

    void UpdateClip(float dt)
    {
        var clip = Clip;
        if (clip == null) return;

        if (_stopping)
        {
            _weight -= dt / MathF.Max(_fadeOut, 1e-4f);
            if (_weight <= 0)
            {
                Clip = null;
                _weight = 0;
                _stopping = false;
            }
            return;
        }

        _weight = _fadeIn <= 0 ? 1f : MathF.Min(1f, _weight + dt / _fadeIn);
        _time += dt * _clipSpeed;
        FireEvents(clip, _time);
        if (_time < clip.Duration) return;

        if (_loop)
        {
            _time = clip.Duration > 0 ? _time % clip.Duration : 0;
            _nextEvent = 0;
            FireEvents(clip, _time);
        }
        else
        {
            _time = clip.Duration;
            Stop(_fadeOut);
        }
    }

    void FireEvents(AnimClip clip, float time)
    {
        var events = clip.Events;
        while (_nextEvent < events.Length && events[_nextEvent].Time <= time)
        {
            var ev = events[_nextEvent++];
            try { Fire(clip, ev); }
            catch (Exception ex) { Log.Exception($"{Entity.Name}: evento de animacion", ex); }
        }
    }

    void Fire(AnimClip clip, AnimEvent ev)
    {
        _args.Entity = Entity;
        _args.Event = ev;
        _args.Clip = clip.Name;
        float freeze = Dispatch(Entity.Scene.Engine, _args);
        if (freeze > 0) Freeze(freeze);
    }

    internal static float Dispatch(Engine? engine, AnimEventArgs args)
    {
        var ev = args.Event;
        float freeze = 0;
        switch (ev.Type)
        {
            case AnimEventType.HitStop:
                if (ev.Global && engine != null) engine.HitStop(ev.Duration);
                else freeze = ev.Duration;
                engine?.Events.Emit("anim:hitStop", args);
                break;
            case AnimEventType.CameraShake:
                engine?.Cameras.Shake(ev.Intensity, ev.Duration);
                engine?.Events.Emit("anim:cameraShake", args);
                break;
            case AnimEventType.Particles:
                engine?.Events.Emit("anim:particles", args);
                break;
            case AnimEventType.Sound:
                engine?.Events.Emit("anim:sound", args);
                break;
            default:
                engine?.Events.Emit(ev.Name, args);
                break;
        }
        return freeze;
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("autoplay", Autoplay);
        w.WriteBoolean("loop", AutoplayLoop);
        w.WriteBoolean("procedural", Procedural);
        w.WriteNumber("breath", Breath);
        w.WriteNumber("swing", Swing);
        w.WriteNumber("runSpeed", RunSpeed);
        w.WriteNumber("speed", PlaybackSpeed);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        Autoplay = d.Str("autoplay", Autoplay);
        AutoplayLoop = d.Flag("loop", AutoplayLoop);
        Procedural = d.Flag("procedural", Procedural);
        Breath = d.Num("breath", Breath);
        Swing = d.Num("swing", Swing);
        RunSpeed = d.Num("runSpeed", RunSpeed);
        PlaybackSpeed = Math.Clamp(d.Num("speed", PlaybackSpeed), 0f, 10f);
        if (d.Has("moveSpeed")) SpeedOverride = d.Num("moveSpeed");
        Enabled = d.Flag("enabled", Enabled);
    }
}
