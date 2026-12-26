using System.Numerics;
using System.Text.Json;
using OneScript.Anim;
using OneScript.Core;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Audio;

public sealed class AudioEngine : IDisposable
{
    struct Voice
    {
        public int Id;
        public bool Active;
        public bool Alias;
        public Sound Sound;
        public SoundAsset Clip;
        public bool Spatial;
        public Vector3 Position;
        public Entity? Follow;
        public float Volume, Pitch, MinDistance, MaxDistance;
        public bool Loop;
    }

    const int MaxVoices = 32;

    readonly AssetCache _assets;
    readonly ProjectPaths _paths;
    readonly Dictionary<string, SoundAsset> _clips = new(StringComparer.OrdinalIgnoreCase);
    readonly Voice[] _voices = new Voice[MaxVoices];
    int _nextId = 1;
    Music _music;
    bool _musicLoaded;
    float _musicGain;
    float _musicFade;
    Vector3 _listener;
    Vector3 _right = Vector3.UnitX;

    public bool Available { get; }
    public float MasterVolume = 1f;
    public float SfxVolume = 1f;
    public float MusicVolume = 0.6f;
    public string MusicPath { get; private set; } = "";
    public bool MusicLoop = true;

    public AudioEngine(AssetCache assets, ProjectPaths paths, EventBus events)
    {
        _assets = assets;
        _paths = paths;
        Raylib.InitAudioDevice();
        Available = Raylib.IsAudioDeviceReady();
        if (!Available) Log.Warn("No hay dispositivo de audio: el sonido queda desactivado");
        events.Subscribe("anim:sound", OnAnimSound);
    }

    public int ActiveVoices
    {
        get
        {
            int n = 0;
            for (int i = 0; i < MaxVoices; i++) if (_voices[i].Active) n++;
            return n;
        }
    }

    void OnAnimSound(object? payload)
    {
        if (payload is not AnimEventArgs a) return;
        string path = a.Event.Path.Length > 0 ? a.Event.Path : a.Event.Name;
        if (path.Length == 0) return;
        try { Play(path, a.Entity.WorldPosition, a.Event.Intensity > 0 ? a.Event.Intensity : 1f, follow: a.Entity); }
        catch (Exception ex) { Log.Warn($"Sonido de animacion '{path}': {ex.Message}"); }
    }

    SoundAsset Clip(string path)
    {
        if (_clips.TryGetValue(path, out var c)) return c;
        c = _assets.AcquireSound(path);
        _clips[path] = c;
        return c;
    }

    public void Reload(string path)
    {
        if (!Available || _assets.LoadedSound(path) is not { } asset) return;
        for (int i = 0; i < MaxVoices; i++)
            if (_voices[i].Active && ReferenceEquals(_voices[i].Clip, asset)) Release(ref _voices[i]);
        _assets.ReloadSound(asset);
    }

    public void Preload(string path)
    {
        if (Available) Clip(path);
    }

    public int Play(string path, Vector3? position = null, float volume = 1f, float pitch = 1f, bool loop = false, Entity? follow = null, float minDistance = 2f, float maxDistance = 40f)
    {
        if (!Available) return -1;
        var clip = Clip(path);
        int slot = -1, oldest = int.MaxValue;
        for (int i = 0; i < MaxVoices; i++)
        {
            if (!_voices[i].Active)
            {
                slot = i;
                break;
            }
            if (!_voices[i].Loop && _voices[i].Id < oldest)
            {
                oldest = _voices[i].Id;
                slot = i;
            }
        }
        if (slot < 0) return -1;
        if (_voices[slot].Active) Release(ref _voices[slot]);

        bool baseBusy = false;
        for (int i = 0; i < MaxVoices; i++)
            if (_voices[i].Active && !_voices[i].Alias && ReferenceEquals(_voices[i].Clip, clip)) baseBusy = true;

        ref var v = ref _voices[slot];
        v.Id = _nextId++;
        v.Active = true;
        v.Clip = clip;
        v.Alias = baseBusy;
        v.Sound = baseBusy ? Raylib.LoadSoundAlias(clip.Sound) : clip.Sound;
        v.Spatial = position.HasValue || follow != null;
        v.Position = position ?? Vector3.Zero;
        v.Follow = follow;
        v.Volume = Math.Clamp(volume, 0f, 4f);
        v.Pitch = Math.Clamp(pitch, 0.1f, 4f);
        v.MinDistance = MathF.Max(minDistance, 0.01f);
        v.MaxDistance = MathF.Max(maxDistance, v.MinDistance + 0.01f);
        v.Loop = loop;
        Raylib.SetSoundPitch(v.Sound, v.Pitch);
        Apply(ref v);
        Raylib.PlaySound(v.Sound);
        return v.Id;
    }

    public bool Stop(int id)
    {
        for (int i = 0; i < MaxVoices; i++)
        {
            if (!_voices[i].Active || _voices[i].Id != id) continue;
            Release(ref _voices[i]);
            return true;
        }
        return false;
    }

    public bool IsPlaying(int id)
    {
        for (int i = 0; i < MaxVoices; i++)
            if (_voices[i].Active && _voices[i].Id == id) return true;
        return false;
    }

    public void StopAll()
    {
        for (int i = 0; i < MaxVoices; i++)
            if (_voices[i].Active) Release(ref _voices[i]);
    }

    void Release(ref Voice v)
    {
        Raylib.StopSound(v.Sound);
        if (v.Alias) Raylib.UnloadSoundAlias(v.Sound);
        v = default;
    }

    void Apply(ref Voice v)
    {
        float gain = v.Volume * SfxVolume * MasterVolume;
        float pan = 0.5f;
        if (v.Spatial)
        {
            var pos = v.Follow is { IsDestroyed: false } f ? f.WorldPosition : v.Position;
            var d = pos - _listener;
            float dist = d.Length();
            float att = dist <= v.MinDistance ? 1f : dist >= v.MaxDistance ? 0f : 1f - (dist - v.MinDistance) / (v.MaxDistance - v.MinDistance);
            gain *= att * att;
            if (dist > 1e-3f) pan = 0.5f - 0.45f * Vector3.Dot(d / dist, _right);
        }
        Raylib.SetSoundVolume(v.Sound, gain);
        Raylib.SetSoundPan(v.Sound, pan);
    }

    public void PlayMusic(string path, bool loop = true, float fadeIn = 1f)
    {
        if (!Available) return;
        string full = _paths.Resolve(path, AssetCache.SoundExtensions);
        if (!File.Exists(full)) throw new FileNotFoundException($"No existe el audio '{path}'");
        StopMusic();
        _music = Raylib.LoadMusicStream(full);
        _musicLoaded = true;
        MusicPath = _paths.Relative(full);
        MusicLoop = loop;
        _music.Looping = loop;
        _musicGain = fadeIn > 0 ? 0f : 1f;
        _musicFade = fadeIn > 0 ? 1f / fadeIn : 0f;
        Raylib.SetMusicVolume(_music, _musicGain * MusicVolume * MasterVolume);
        Raylib.PlayMusicStream(_music);
    }

    public void StopMusic()
    {
        if (!_musicLoaded) return;
        Raylib.StopMusicStream(_music);
        Raylib.UnloadMusicStream(_music);
        _musicLoaded = false;
        MusicPath = "";
    }

    public void Update(Camera3D cam, float dt)
    {
        if (!Available) return;
        _listener = cam.Position;
        var fwd = cam.Target - cam.Position;
        if (fwd.LengthSquared() > 1e-8f)
        {
            var r = Vector3.Cross(Vector3.Normalize(fwd), Vector3.UnitY);
            if (r.LengthSquared() > 1e-8f) _right = Vector3.Normalize(r);
        }

        for (int i = 0; i < MaxVoices; i++)
        {
            ref var v = ref _voices[i];
            if (!v.Active) continue;
            if (v.Follow is { IsDestroyed: true })
            {
                Release(ref v);
                continue;
            }
            if (!Raylib.IsSoundPlaying(v.Sound))
            {
                if (!v.Loop)
                {
                    Release(ref v);
                    continue;
                }
                Raylib.PlaySound(v.Sound);
            }
            Apply(ref v);
        }

        if (_musicLoaded)
        {
            Raylib.UpdateMusicStream(_music);
            if (_musicGain < 1f && _musicFade > 0) _musicGain = MathF.Min(1f, _musicGain + _musicFade * dt);
            Raylib.SetMusicVolume(_music, _musicGain * MusicVolume * MasterVolume);
            if (!MusicLoop && !Raylib.IsMusicStreamPlaying(_music)) StopMusic();
        }
    }

    public void Dispose()
    {
        StopAll();
        StopMusic();
        foreach (var c in _clips.Values) _assets.Release(c);
        _clips.Clear();
    }

    public void CloseDevice()
    {
        if (Available && Raylib.IsAudioDeviceReady()) Raylib.CloseAudioDevice();
    }
}

public sealed class AudioSource : Component
{
    public override string TypeName => "AudioSource";

    public string Clip = "";
    public float Volume = 1f;
    public float Pitch = 1f;
    public bool Loop;
    public bool PlayOnStart = true;
    public bool Spatial = true;
    public float MinDistance = 2f;
    public float MaxDistance = 40f;
    int _voice = -1;

    public bool IsPlaying => _voice > 0 && (Entity.Scene.Engine?.Audio.IsPlaying(_voice) ?? false);

    public void Play()
    {
        var audio = Entity.Scene.Engine?.Audio;
        if (audio == null || Clip.Length == 0) return;
        Stop();
        try
        {
            _voice = Spatial
                ? audio.Play(Clip, null, Volume, Pitch, Loop, Entity, MinDistance, MaxDistance)
                : audio.Play(Clip, null, Volume, Pitch, Loop);
        }
        catch (Exception ex) { Log.Warn($"AudioSource '{Entity.Name}': {ex.Message}"); }
    }

    public void Stop()
    {
        if (_voice > 0) Entity.Scene.Engine?.Audio.Stop(_voice);
        _voice = -1;
    }

    protected internal override void OnStart()
    {
        if (PlayOnStart) Play();
    }

    protected internal override void OnDetach() => Stop();

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("clip", Clip);
        w.WriteNumber("volume", Volume);
        w.WriteNumber("pitch", Pitch);
        w.WriteBoolean("loop", Loop);
        w.WriteBoolean("playOnStart", PlayOnStart);
        w.WriteBoolean("spatial", Spatial);
        w.WriteNumber("minDistance", MinDistance);
        w.WriteNumber("maxDistance", MaxDistance);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        Clip = d.Str("clip", Clip);
        Volume = Math.Clamp(d.Num("volume", Volume), 0f, 4f);
        Pitch = Math.Clamp(d.Num("pitch", Pitch), 0.1f, 4f);
        Loop = d.Flag("loop", Loop);
        PlayOnStart = d.Flag("playOnStart", PlayOnStart);
        Spatial = d.Flag("spatial", Spatial);
        MinDistance = MathF.Max(d.Num("minDistance", MinDistance), 0.01f);
        MaxDistance = MathF.Max(d.Num("maxDistance", MaxDistance), MinDistance + 0.01f);
        Enabled = d.Flag("enabled", Enabled);
    }
}
