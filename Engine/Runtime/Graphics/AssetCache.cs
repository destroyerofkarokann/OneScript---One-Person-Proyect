using System.Numerics;
using OneScript.Audio;
using OneScript.Core;
using OneScript.Modeling;
using OneScript.Procedural;
using Raylib_cs;

namespace OneScript.Graphics;

public interface IMeshDeformer
{
    void Prepare(ModelAsset asset);
    void Deform(ModelAsset asset);
}

public sealed class ModelAsset
{
    public required string Key { get; init; }
    public Model Model;
    public BoundingBox Bounds;
    public Matrix4x4 BaseTransform = Matrix4x4.Identity;
    public bool Builtin { get; init; }
    public int RefCount { get; internal set; }
    public int MeshCount => Model.MeshCount;
    public Mesh[]? OutlineMeshes { get; internal set; }
    internal bool OutlineTried;
    internal bool SharedOutline;
    public RigBody? Rig { get; internal init; }
}

public sealed class TextureAsset
{
    public required string Key { get; init; }
    public Texture2D Texture;
    public int RefCount { get; internal set; }
}

public sealed class SoundAsset
{
    public required string Key { get; init; }
    public Sound Sound;
    public int RefCount { get; internal set; }
}

public sealed class AssetCache : IDisposable
{
    public const string PrimitivePrefix = "prim:";
    public static readonly string[] ModelExtensions = { ".glb", ".gltf", ".obj" };
    public static readonly string[] TextureExtensions = { ".png", ".jpg", ".jpeg" };
    public static readonly string[] SoundExtensions = { ".wav", ".ogg", ".mp3" };
    public static readonly string[] Primitives = { "cube", "sphere", "cylinder", "cone", "plane", "grid", "torus" };

    readonly ProjectPaths _paths;
    readonly Dictionary<string, ModelAsset> _models = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, TextureAsset> _textures = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, SoundAsset> _sounds = new(StringComparer.OrdinalIgnoreCase);
    Shader? _shader;
    int _rigSerial;
    bool _dirty;

    public AssetCache(ProjectPaths paths) => _paths = paths;

    public int ModelCount => _models.Count;
    public int TextureCount => _textures.Count;
    public int SoundCount => _sounds.Count;

    public Shader? DefaultShader
    {
        get => _shader;
        set
        {
            _shader = value;
            if (value is { } s)
                foreach (var m in _models.Values) ApplyShader(m.Model, s);
        }
    }

    public ModelAsset AcquireModel(string source)
    {
        string key = KeyFor(source);
        bool rig = RigSpec.IsSpec(key);
        string slot = rig ? $"{key}#{++_rigSerial}" : key;
        if (!_models.TryGetValue(slot, out var asset))
        {
            asset = rig ? CreateRig(key) : key.StartsWith(PrimitivePrefix) ? CreatePrimitive(key) : IsForma(key) ? CreateForma(key) : LoadModelFile(key);
            if (_shader is { } s) ApplyShader(asset.Model, s);
            _models[slot] = asset;
        }
        asset.RefCount++;
        return asset;
    }

    static bool IsForma(string source) => source.StartsWith(FormaParser.Prefix, StringComparison.OrdinalIgnoreCase);

    static ModelAsset CreateForma(string key)
    {
        var model = Forma.Parse(key[FormaParser.Prefix.Length..]).Build().ToModel();
        return new ModelAsset { Key = key, Model = model, Bounds = Raylib.GetModelBoundingBox(model) };
    }

    static unsafe ModelAsset CreateRig(string key)
    {
        var body = RigBody.Get(RigSpec.Parse(key));
        var model = Raylib.LoadModelFromMesh(body.ToMesh());
        return new ModelAsset
        {
            Key = key, Model = model, Bounds = Raylib.GetModelBoundingBox(model), Rig = body,
            OutlineMeshes = new[] { model.Meshes[0] }, OutlineTried = true, SharedOutline = true
        };
    }

    public bool EnsureOutline(ModelAsset asset)
    {
        if (!asset.OutlineTried)
        {
            asset.OutlineTried = true;
            try { asset.OutlineMeshes = OutlineMesh.Build(asset.Model); }
            catch (Exception ex) { Log.Exception($"Contorno de {asset.Key}", ex); }
        }
        return asset.OutlineMeshes is { Length: > 0 };
    }

    public bool Reload(string source)
    {
        string key = KeyFor(source);
        if (!_models.TryGetValue(key, out var asset) || asset.Builtin || IsForma(key)) return false;
        var fresh = LoadModelFile(key);
        if (_shader is { } s) ApplyShader(fresh.Model, s);
        UnloadModel(asset.Model);
        OutlineMesh.Unload(asset.OutlineMeshes);
        asset.OutlineMeshes = null;
        asset.OutlineTried = false;
        asset.Model = fresh.Model;
        asset.Bounds = fresh.Bounds;
        return true;
    }

    public void Release(ModelAsset? asset)
    {
        if (asset == null || asset.RefCount <= 0) return;
        asset.RefCount--;
        if (asset.RefCount == 0 && !asset.Builtin) _dirty = true;
    }

    public TextureAsset AcquireTexture(string path)
    {
        if (TextureSpec.IsSpec(path)) return AcquireGenerated(TextureSpec.Parse(path));
        string full = _paths.Resolve(path, TextureExtensions);
        string key = _paths.Relative(full);
        if (!_textures.TryGetValue(key, out var asset))
        {
            _textures[key] = asset = new TextureAsset { Key = key, Texture = LoadTextureFile(full, key) };
        }
        asset.RefCount++;
        return asset;
    }

    static Texture2D LoadTextureFile(string full, string key)
    {
        if (!File.Exists(full)) throw new FileNotFoundException($"No existe {key}");
        var tex = Raylib.LoadTexture(full);
        if (tex.Id == 0) throw new InvalidDataException($"No se pudo cargar la textura {key}");
        Raylib.GenTextureMipmaps(ref tex);
        Raylib.SetTextureFilter(tex, TextureFilter.Trilinear);
        return tex;
    }

    TextureAsset AcquireGenerated(TextureSpec spec)
    {
        string key = spec.ToString();
        if (!_textures.TryGetValue(key, out var asset))
        {
            var map = TextureGen.Generate(spec);
            _textures[key] = asset = new TextureAsset { Key = key, Texture = TextureGen.Upload(map.Pixels, map.Size, map.Size) };
        }
        asset.RefCount++;
        return asset;
    }

    public bool ReloadTexture(string path)
    {
        string full = _paths.Resolve(path, TextureExtensions);
        string key = _paths.Relative(full);
        if (!_textures.TryGetValue(key, out var asset)) return false;
        var fresh = LoadTextureFile(full, key);
        Raylib.UnloadTexture(asset.Texture);
        asset.Texture = fresh;
        return true;
    }

    public void Release(TextureAsset? asset)
    {
        if (asset == null || asset.RefCount <= 0) return;
        if (--asset.RefCount == 0) _dirty = true;
    }

    public SoundAsset AcquireSound(string path)
    {
        if (!Raylib.IsAudioDeviceReady()) throw new InvalidOperationException("El dispositivo de audio no esta iniciado");
        if (SynthSpec.IsSpec(path)) return AcquireSynth(SynthSpec.Parse(path));
        string full = _paths.Resolve(path, SoundExtensions);
        string key = _paths.Relative(full);
        if (!_sounds.TryGetValue(key, out var asset))
        {
            if (!File.Exists(full)) throw new FileNotFoundException($"No existe {key}");
            var snd = Raylib.LoadSound(full);
            if (snd.FrameCount == 0) throw new InvalidDataException($"No se pudo cargar el audio {key}");
            _sounds[key] = asset = new SoundAsset { Key = key, Sound = snd };
        }
        asset.RefCount++;
        return asset;
    }

    public SoundAsset? LoadedSound(string path) =>
        _sounds.GetValueOrDefault(_paths.Relative(_paths.Resolve(path, SoundExtensions)));

    public void ReloadSound(SoundAsset asset)
    {
        var fresh = Raylib.LoadSound(_paths.Resolve(asset.Key, SoundExtensions));
        if (fresh.FrameCount == 0) throw new InvalidDataException($"No se pudo cargar el audio {asset.Key}");
        Raylib.UnloadSound(asset.Sound);
        asset.Sound = fresh;
    }

    SoundAsset AcquireSynth(SynthSpec spec)
    {
        string key = spec.ToString();
        if (!_sounds.TryGetValue(key, out var asset))
        {
            var wave = Raylib.LoadWaveFromMemory(".wav", AudioSynth.Wav(spec));
            if (wave.SampleCount == 0) throw new InvalidDataException($"No se pudo sintetizar {key}");
            var sound = Raylib.LoadSoundFromWave(wave);
            Raylib.UnloadWave(wave);
            _sounds[key] = asset = new SoundAsset { Key = key, Sound = sound };
        }
        asset.RefCount++;
        return asset;
    }

    public void Release(SoundAsset? asset)
    {
        if (asset == null || asset.RefCount <= 0) return;
        if (--asset.RefCount == 0) _dirty = true;
    }

    public string KeyFor(string source)
    {
        string s = source.Trim();
        if (RigSpec.IsSpec(s)) return RigSpec.Parse(s).ToString();
        if (IsForma(s)) return FormaParser.Prefix + s[FormaParser.Prefix.Length..].Trim();
        if (s.StartsWith(PrimitivePrefix, StringComparison.OrdinalIgnoreCase))
        {
            string name = s[PrimitivePrefix.Length..].ToLowerInvariant();
            if (!Primitives.Contains(name))
                throw new ArgumentException($"Primitiva desconocida '{name}' (disponibles: {string.Join(", ", Primitives)})");
            return PrimitivePrefix + name;
        }
        return _paths.Relative(_paths.Resolve(s, ModelExtensions));
    }

    public void Collect()
    {
        if (!_dirty) return;
        _dirty = false;
        foreach (var key in _models.Where(p => p.Value.RefCount == 0 && !p.Value.Builtin).Select(p => p.Key).ToArray())
        {
            UnloadModel(_models[key].Model);
            if (!_models[key].SharedOutline) OutlineMesh.Unload(_models[key].OutlineMeshes);
            _models.Remove(key);
        }
        foreach (var key in _textures.Where(p => p.Value.RefCount == 0).Select(p => p.Key).ToArray())
        {
            Raylib.UnloadTexture(_textures[key].Texture);
            _textures.Remove(key);
        }
        foreach (var key in _sounds.Where(p => p.Value.RefCount == 0).Select(p => p.Key).ToArray())
        {
            Raylib.UnloadSound(_sounds[key].Sound);
            _sounds.Remove(key);
        }
    }

    public object Describe() => new
    {
        models = _models.Values.Select(m => new { key = m.Key, refs = m.RefCount, meshes = m.MeshCount }).ToArray(),
        textures = _textures.Values.Select(t => new { key = t.Key, refs = t.RefCount }).ToArray(),
        sounds = _sounds.Values.Select(s => new { key = s.Key, refs = s.RefCount }).ToArray()
    };

    ModelAsset LoadModelFile(string key)
    {
        string full = _paths.Resolve(key, ModelExtensions);
        if (!File.Exists(full)) throw new FileNotFoundException($"No existe {key}");
        if (full.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) || full.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase))
        {
            try { SharpGLTF.Schema2.ModelRoot.Load(full); }
            catch (Exception ex) { throw new InvalidDataException($"glTF invalido ({key}): {ex.Message}"); }
        }
        var model = Raylib.LoadModel(full);
        if (model.MeshCount == 0)
        {
            Raylib.UnloadModel(model);
            throw new InvalidDataException($"El modelo {key} no tiene mallas");
        }
        Log.Info($"Modelo cargado: {key} ({model.MeshCount} mallas)");
        return new ModelAsset { Key = key, Model = model, Bounds = Raylib.GetModelBoundingBox(model) };
    }

    static ModelAsset CreatePrimitive(string key)
    {
        string name = key[PrimitivePrefix.Length..];
        var offset = Matrix4x4.Identity;
        Mesh mesh;
        switch (name)
        {
            case "sphere": mesh = Raylib.GenMeshSphere(0.5f, 16, 24); break;
            case "cylinder": mesh = Raylib.GenMeshCylinder(0.5f, 1f, 24); offset = Matrix4x4.CreateTranslation(0, -0.5f, 0); break;
            case "cone": mesh = Raylib.GenMeshCone(0.5f, 1f, 24); offset = Matrix4x4.CreateTranslation(0, -0.5f, 0); break;
            case "plane": mesh = Raylib.GenMeshPlane(1f, 1f, 1, 1); break;
            case "grid": mesh = Raylib.GenMeshPlane(1f, 1f, 48, 48); break;
            case "torus": mesh = Raylib.GenMeshTorus(0.4f, 1f, 24, 16); break;
            default: mesh = Raylib.GenMeshCube(1f, 1f, 1f); break;
        }
        var model = Raylib.LoadModelFromMesh(mesh);
        return new ModelAsset
        {
            Key = key, Model = model, Bounds = Raylib.GetModelBoundingBox(model), BaseTransform = offset, Builtin = true
        };
    }

    static unsafe void ApplyShader(Model model, Shader shader)
    {
        for (int i = 0; i < model.MaterialCount; i++) model.Materials[i].Shader = shader;
    }

    static unsafe void UnloadModel(Model model)
    {
        uint fallback = Rlgl.GetTextureIdDefault();
        var unloaded = new HashSet<uint>();
        for (int i = 0; i < model.MaterialCount; i++)
        {
            var maps = model.Materials[i].Maps;
            if (maps == null) continue;
            for (int m = 0; m < 12; m++)
            {
                var tex = maps[m].Texture;
                if (tex.Id == 0 || tex.Id == fallback || !unloaded.Add(tex.Id)) continue;
                Raylib.UnloadTexture(tex);
            }
        }
        Raylib.UnloadModel(model);
    }

    public void Dispose()
    {
        foreach (var m in _models.Values)
        {
            UnloadModel(m.Model);
            if (!m.SharedOutline) OutlineMesh.Unload(m.OutlineMeshes);
        }
        foreach (var t in _textures.Values) Raylib.UnloadTexture(t.Texture);
        foreach (var s in _sounds.Values) Raylib.UnloadSound(s.Sound);
        _models.Clear();
        _textures.Clear();
        _sounds.Clear();
    }
}
