using System.Numerics;
using System.Text.Json;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Core;

public sealed partial class SceneManager
{
    public const string SceneFormat = "onescript.scene";
    public const string PrefabFormat = "onescript.prefab";

    readonly List<Entity> _entities = new(1024);
    readonly Dictionary<string, Entity> _byName = new(StringComparer.Ordinal);
    readonly Dictionary<int, Entity> _byId = new();
    readonly List<Entity> _pendingDestroy = new(64);
    readonly EnvironmentSystem _environment;
    int _nextId = 1;
    int _iterating;

    public SceneManager(AssetCache assets, EnvironmentSystem environment)
    {
        Assets = assets;
        _environment = environment;
    }

    public AssetCache Assets { get; }
    public Engine? Engine { get; internal set; }
    public string Name = "main";
    public IReadOnlyList<Entity> Entities => _entities;
    public int Count => _entities.Count;

    public event Action<Entity>? EntityDestroyed;
    public event Action? Cleared;

    public Entity Create(string? name = null, Entity? parent = null)
    {
        var e = new Entity(this, _nextId++, UniqueName(string.IsNullOrWhiteSpace(name) ? "Entity" : name.Trim()));
        Register(e);
        if (parent != null) e.SetParent(parent);
        return e;
    }

    public string UniqueName(string baseName)
    {
        if (!_byName.ContainsKey(baseName)) return baseName;
        for (int i = 1; ; i++)
        {
            string candidate = $"{baseName}_{i}";
            if (!_byName.ContainsKey(candidate)) return candidate;
        }
    }

    public bool Exists(string name) => _byName.ContainsKey(name);

    public Entity? Find(string name) => _byName.TryGetValue(name, out var e) ? e : null;

    public Entity? FindById(int id) => _byId.TryGetValue(id, out var e) ? e : null;

    public Entity Require(string name) => Find(name) ?? throw new KeyNotFoundException($"No existe la entidad '{name}'");

    public Entity? FindByTag(string tag)
    {
        for (int i = 0; i < _entities.Count; i++)
            if (_entities[i].Tag == tag) return _entities[i];
        return null;
    }

    public void Rename(Entity e, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0) throw new ArgumentException("Nombre vacio");
        if (newName == e.Name) return;
        if (_byName.ContainsKey(newName)) throw new InvalidOperationException($"Ya existe una entidad '{newName}'");
        _byName.Remove(e.Name);
        e.Name = newName;
        _byName[newName] = e;
    }

    public void Destroy(Entity e)
    {
        if (e.IsDestroyed) return;
        if (_iterating > 0)
        {
            if (!_pendingDestroy.Contains(e)) _pendingDestroy.Add(e);
            return;
        }
        DestroyNow(e);
    }

    public void FlushDestroyed()
    {
        for (int i = 0; i < _pendingDestroy.Count; i++)
            if (!_pendingDestroy[i].IsDestroyed) DestroyNow(_pendingDestroy[i]);
        _pendingDestroy.Clear();
    }

    void DestroyNow(Entity e)
    {
        for (int i = e.Children.Count - 1; i >= 0; i--) DestroyNow(e.Children[i]);
        e.DetachAllComponents();
        e.DetachFromParent();
        _byName.Remove(e.Name);
        _byId.Remove(e.Id);
        _entities.Remove(e);
        e.IsDestroyed = true;
        EntityDestroyed?.Invoke(e);
    }

    public void Clear()
    {
        for (int i = 0; i < _entities.Count; i++) _entities[i].DetachAllComponents();
        var old = _entities.ToArray();
        _entities.Clear();
        _byName.Clear();
        _byId.Clear();
        _pendingDestroy.Clear();
        _nextId = 1;
        foreach (var e in old)
        {
            e.IsDestroyed = true;
            EntityDestroyed?.Invoke(e);
        }
        Cleared?.Invoke();
    }

    public void UpdateTransforms()
    {
        var identity = Matrix4x4.Identity;
        for (int i = 0; i < _entities.Count; i++)
            if (_entities[i].Parent == null) _entities[i].ComputeWorld(identity);
    }

    public void ResetStarted()
    {
        for (int i = 0; i < _entities.Count; i++)
        {
            var comps = _entities[i].Components;
            for (int c = 0; c < comps.Count; c++) comps[c].Started = false;
        }
    }

    public void Update(float dt) => Iterate(dt, false);

    public void FixedUpdate(float fixedDt) => Iterate(fixedDt, true);

    public void UpdateEditMode(float dt)
    {
        _iterating++;
        try
        {
            for (int i = 0; i < _entities.Count; i++)
            {
                var e = _entities[i];
                if (e.IsDestroyed || !e.ActiveInHierarchy) continue;
                var comps = e.Components;
                for (int c = 0; c < comps.Count; c++)
                {
                    var comp = comps[c];
                    if (!comp.Enabled || !comp.RunInEditMode) continue;
                    try { comp.OnUpdate(dt); }
                    catch (Exception ex) { Log.Exception($"{e.Name}.{comp.TypeName}", ex); }
                }
            }
        }
        finally
        {
            _iterating--;
        }
        if (_iterating == 0) FlushDestroyed();
    }

    static void RunAfterApply(Entity e)
    {
        var comps = e.Components;
        for (int c = 0; c < comps.Count; c++)
        {
            if (comps[c] is not IAfterApply a) continue;
            try { a.AfterApply(); }
            catch (Exception ex) { Log.Exception($"{e.Name}.{comps[c].TypeName}", ex); }
        }
    }

    void Iterate(float dt, bool fixedStep)
    {
        _iterating++;
        try
        {
            for (int i = 0; i < _entities.Count; i++)
            {
                var e = _entities[i];
                if (e.IsDestroyed || !e.ActiveInHierarchy) continue;
                var comps = e.Components;
                for (int c = 0; c < comps.Count; c++)
                {
                    var comp = comps[c];
                    if (!comp.Enabled) continue;
                    try
                    {
                        if (!comp.Started)
                        {
                            comp.Started = true;
                            comp.OnStart();
                        }
                        if (fixedStep) comp.OnFixedUpdate(dt);
                        else comp.OnUpdate(dt);
                    }
                    catch (Exception ex)
                    {
                        Log.Exception($"{e.Name}.{comp.TypeName}", ex);
                    }
                }
            }
        }
        finally
        {
            _iterating--;
        }
        if (_iterating == 0) FlushDestroyed();
    }

    public void ApplyEntityJson(Entity e, JsonElement j)
    {
        if (j.Has("rename")) Rename(e, j.Str("rename"));
        e.Active = j.Flag("active", e.Active);
        e.Tag = j.Str("tag", e.Tag);
        e.Layer = j.Int("layer", e.Layer);
        e.Position = j.Vec3("position", e.Position);
        e.Rotation = j.Rot("rotation", e.Rotation);
        e.Scale = j.Scale3("scale", e.Scale);

        if (j.ValueKind == JsonValueKind.Object && j.TryGetProperty("parent", out var p))
        {
            Entity? parent = p.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String when p.GetString() is "" => null,
                JsonValueKind.String => Require(p.GetString()!),
                JsonValueKind.Number => FindById(p.GetInt32()) ?? throw new KeyNotFoundException($"No existe la entidad con id {p.GetInt32()}"),
                _ => throw JsonUtil.Bad("parent", "nombre, id o null")
            };
            e.SetParent(parent, j.Flag("keepWorld"));
        }

        string? source = j.Has("primitive") ? "prim:" + j.Str("primitive") : j.Has("model") ? j.Str("model") : null;
        var renderer = e.GetComponent<MeshRenderer>();
        if (renderer == null && source != null)
        {
            renderer = new MeshRenderer { Source = MeshRenderer.Normalize(source), Color = j.Col("color", Color.White) };
            e.AddComponent(renderer);
        }
        else if (renderer != null)
        {
            if (source != null) renderer.SetSource(source);
            renderer.Color = j.Col("color", renderer.Color);
        }
        renderer?.ReadLook(j);

        if (j.Has("collider", out var col))
        {
            if (col.ValueKind == JsonValueKind.False)
            {
                if (e.GetComponent<Collider>() is { } existing) e.RemoveComponent(existing);
            }
            else
            {
                var c = e.GetComponent<Collider>();
                if (c == null)
                {
                    c = new Collider();
                    if (renderer != null) c.FitTo(renderer);
                    c.Read(col);
                    e.AddComponent(c);
                }
                else c.Read(col);
            }
        }

        if (j.Has("camera", out var cam)) AddOrUpdateComponent(e, "Camera", cam);
        if (j.Has("rig", out var rig) && rig.ValueKind != JsonValueKind.False) AddOrUpdateComponent(e, "Rig", rig);
        if (j.Has("animator", out var anim) && anim.ValueKind != JsonValueKind.False) AddOrUpdateComponent(e, "Animator", anim);
        foreach (var (key, type) in Shortcuts)
        {
            if (!j.Has(key, out var data)) continue;
            if (data.ValueKind == JsonValueKind.False)
            {
                if (e.GetComponent(type) is { } existing) e.RemoveComponent(existing);
            }
            else AddOrUpdateComponent(e, type, data);
        }

        if (j.Has("components", out var comps))
        {
            if (comps.ValueKind != JsonValueKind.Array) throw JsonUtil.Bad("components", "una lista");
            foreach (var c in comps.EnumerateArray())
                AddOrUpdateComponent(e, c.Str("type"), c);
        }

        if (j.Has("removeComponents", out var remove))
            foreach (var r in remove.EnumerateArray())
                if (e.GetComponent(r.GetString() ?? "") is { } comp) e.RemoveComponent(comp);

        RunAfterApply(e);
    }

    static readonly (string Key, string Type)[] Shortcuts =
    {
        ("rigidbody", "Rigidbody"), ("navAgent", "NavAgent"), ("emitter", "ParticleEmitter"),
        ("audio", "AudioSource"), ("terrain", "Terrain"), ("scatter", "Scatter"), ("motor", "CharacterMotor"), ("light", "Light"),
        ("rig18", "Rig18"), ("animator18", "AnimatorRig18")
    };

    public Component AddOrUpdateComponent(Entity e, string type, JsonElement data)
    {
        if (string.IsNullOrWhiteSpace(type)) throw new ArgumentException("Falta 'type' en el componente");
        if (type.EndsWith("Collider", StringComparison.OrdinalIgnoreCase) && type.Length > 8 && ComponentFactory.IsBuiltin(type) && e.GetComponent<Collider>() is { } old)
        {
            old.Shape = ((Collider)ComponentFactory.Create(type)).Shape;
            old.Read(data);
            return old;
        }
        if (e.GetComponent(type) is MissingComponent && ComponentFactory.Has(type)) ResolveMissing(e);
        var existing = e.GetComponent(type);
        if (existing != null)
        {
            existing.Read(data);
            return existing;
        }
        var c = ComponentFactory.Create(type);
        c.Read(data);
        e.AddComponent(c);
        return c;
    }

    public int ResolveMissing()
    {
        int count = 0;
        for (int i = 0; i < _entities.Count; i++) count += ResolveMissing(_entities[i]);
        return count;
    }

    static int ResolveMissing(Entity e)
    {
        int count = 0;
        for (int i = e.Components.Count - 1; i >= 0; i--)
        {
            if (e.Components[i] is not MissingComponent missing || !ComponentFactory.Has(missing.TypeName)) continue;
            string type = missing.TypeName;
            string data = JsonUtil.Write(w =>
            {
                w.WriteStartObject();
                w.WriteBoolean("enabled", missing.Enabled);
                missing.Write(w);
                w.WriteEndObject();
            });
            try
            {
                using var doc = JsonDocument.Parse(data);
                var fresh = ComponentFactory.Create(type);
                fresh.Read(doc.RootElement);
                e.RemoveComponent(missing);
                e.AddComponent(fresh);
                count++;
            }
            catch (Exception ex) { Log.Exception($"{e.Name}.{type}", ex); }
        }
        return count;
    }

    public string Serialize() => JsonUtil.Write(w =>
    {
        w.WriteStartObject();
        w.WriteString("format", SceneFormat);
        w.WriteNumber("version", 1);
        w.WriteString("name", Name);
        w.WriteStartObject("environment");
        _environment.Write(w);
        w.WriteEndObject();
        w.WriteStartArray("entities");
        for (int i = 0; i < _entities.Count; i++)
            if (_entities[i].Parent == null) WriteTree(w, _entities[i], true);
        w.WriteEndArray();
        w.WriteEndObject();
    });

    public string SerializePrefab(Entity root) => JsonUtil.Write(w =>
    {
        w.WriteStartObject();
        w.WriteString("format", PrefabFormat);
        w.WriteNumber("version", 1);
        w.WriteString("name", root.Name);
        w.WriteStartArray("entities");
        WriteTree(w, root, false);
        w.WriteEndArray();
        w.WriteEndObject();
    });

    public string SerializeEntity(Entity e) => JsonUtil.Write(w => WriteEntity(w, e, e.Parent?.Id ?? 0));

    void WriteTree(Utf8JsonWriter w, Entity e, bool keepParent)
    {
        WriteEntity(w, e, keepParent ? e.Parent?.Id ?? 0 : 0);
        for (int i = 0; i < e.Children.Count; i++) WriteTree(w, e.Children[i], true);
    }

    static void WriteEntity(Utf8JsonWriter w, Entity e, int parentId)
    {
        w.WriteStartObject();
        w.WriteNumber("id", e.Id);
        w.WriteString("name", e.Name);
        w.WriteNumber("parent", parentId);
        w.WriteBoolean("active", e.Active);
        w.WriteString("tag", e.Tag);
        w.WriteNumber("layer", e.Layer);
        w.WriteVec3("position", e.Position);
        w.WriteQuat("rotation", e.Rotation);
        w.WriteVec3("scale", e.Scale);
        w.WriteStartArray("components");
        foreach (var c in e.Components)
        {
            w.WriteStartObject();
            w.WriteString("type", c.TypeName);
            w.WriteBoolean("enabled", c.Enabled);
            c.Write(w);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    public void Load(string json) => Load(json, true);

    internal void Load(string json, bool rebuild)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;
        string format = root.Str("format", SceneFormat);
        if (format != SceneFormat) throw new InvalidDataException($"No es una escena OneScript (format = '{format}')");
        Clear();
        Name = root.Str("name", "main");
        _environment.Reset();
        if (root.Has("environment", out var env)) _environment.Read(env);
        if (root.Has("entities", out var list)) CreateEntities(list, true, null, rebuild);
        UpdateTransforms();
    }

    public Entity Instantiate(string prefabJson, Entity? parent = null, Vector3? position = null, string? name = null)
    {
        using var doc = JsonDocument.Parse(prefabJson, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;
        string format = root.Str("format", PrefabFormat);
        if (format != PrefabFormat) throw new InvalidDataException($"No es un prefab OneScript (format = '{format}')");
        if (!root.Has("entities", out var list) || list.GetArrayLength() == 0) throw new InvalidDataException("Prefab vacio");
        var created = CreateEntities(list, false, parent);
        var top = created[0];
        if (position is { } pos) top.Position = pos;
        if (!string.IsNullOrWhiteSpace(name)) Rename(top, UniqueName(name));
        UpdateTransforms();
        return top;
    }

    List<Entity> CreateEntities(JsonElement list, bool preserveIds, Entity? rootParent, bool rebuild = true)
    {
        if (list.ValueKind != JsonValueKind.Array) throw JsonUtil.Bad("entities", "una lista");
        var map = new Dictionary<int, Entity>();
        var created = new List<Entity>();
        var items = list.EnumerateArray().ToArray();

        foreach (var item in items)
        {
            int fileId = item.Int("id", 0);
            int id = preserveIds && fileId > 0 && !_byId.ContainsKey(fileId) ? fileId : _nextId++;
            _nextId = Math.Max(_nextId, id + 1);
            var e = new Entity(this, id, UniqueName(item.Str("name", "Entity")));
            Register(e);
            e.Active = item.Flag("active", true);
            e.Tag = item.Str("tag");
            e.Layer = item.Int("layer");
            e.Position = item.Vec3("position", Vector3.Zero);
            e.Rotation = item.Rot("rotation", Quaternion.Identity);
            e.Scale = item.Scale3("scale", Vector3.One);
            if (fileId > 0) map[fileId] = e;
            created.Add(e);
        }

        for (int i = 0; i < items.Length; i++)
        {
            int pid = items[i].Int("parent", 0);
            if (pid != 0 && (map.TryGetValue(pid, out var p) || (preserveIds && _byId.TryGetValue(pid, out p)))) created[i].SetParent(p);
            else if (rootParent != null) created[i].SetParent(rootParent);
        }

        for (int i = 0; i < items.Length; i++)
        {
            if (!items[i].Has("components", out var comps)) continue;
            foreach (var c in comps.EnumerateArray())
            {
                string type = c.Str("type");
                try
                {
                    bool known = ComponentFactory.Has(type);
                    if (!known) Log.Warn($"{created[i].Name}: el componente '{type}' no existe todavia; se conservan sus datos");
                    var comp = known ? ComponentFactory.Create(type) : new MissingComponent(type);
                    comp.Read(c);
                    created[i].AddComponent(comp);
                }
                catch (Exception ex)
                {
                    Log.Warn($"{created[i].Name}: componente '{type}' omitido ({ex.Message})");
                }
            }
        }
        if (rebuild)
            foreach (var e in created) RunAfterApply(e);
        return created;
    }

    void Register(Entity e)
    {
        _entities.Add(e);
        _byName[e.Name] = e;
        _byId[e.Id] = e;
    }

    public void SaveFile(string fullPath) => WriteAtomic(fullPath, Serialize());

    public void LoadFile(string fullPath)
    {
        if (!File.Exists(fullPath)) throw new FileNotFoundException($"No existe {Path.GetFileName(fullPath)}");
        Load(File.ReadAllText(fullPath));
        Log.Info($"Escena cargada: {Path.GetFileName(fullPath)} ({Count} entidades)");
    }

    public void SavePrefabFile(Entity root, string fullPath) => WriteAtomic(fullPath, SerializePrefab(root));

    public Entity InstantiateFile(string fullPath, Entity? parent = null, Vector3? position = null, string? name = null)
    {
        if (!File.Exists(fullPath)) throw new FileNotFoundException($"No existe {Path.GetFileName(fullPath)}");
        return Instantiate(File.ReadAllText(fullPath), parent, position, name);
    }

    public static void WriteAtomic(string fullPath, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        string tmp = fullPath + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, fullPath, true);
    }
}
