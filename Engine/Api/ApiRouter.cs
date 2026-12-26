using System.Numerics;
using System.Text.Json;
using OneScript.Anim;
using OneScript.Core;
using OneScript.Editor;
using OneScript.Graphics;
using OneScript.Meshes;
using OneScript.Modeling;
using OneScript.Particles;
using OneScript.Scripting;
using OneScript.UI;
using OneScript.World;
using Raylib_cs;

namespace OneScript.Api;

public sealed partial class ApiRouter
{
    readonly Engine _engine;
    readonly EditorUI? _editor;
    readonly ScriptHost? _scripts;

    public ApiRouter(Engine engine, EditorUI? editor, ScriptHost? scripts = null)
    {
        _engine = engine;
        _editor = editor;
        _scripts = scripts;
    }

    SceneManager Scene => _engine.Scene;

    public void Handle(ApiRequest r)
    {
        if (r.Method == "GET" && CommandCatalog.Find("GET", r.Path, default) is { } spec) CommandCatalog.CheckQuery(spec, r.Query);
        switch (r.Path)
        {
            case "/commands": Require(r, "GET"); r.Ok(Commands(r)); return;
            case "/scene/state": Require(r, "GET"); r.Ok(SceneState(r)); return;
            case "/viewport/capture": Require(r, "POST"); if (!Checked(r)) QueueViewport(r); return;
            case "/scene/raycast": Require(r, "POST"); if (!Checked(r)) r.Ok(Raycast(r.Body)); return;
            case "/scene/save": Require(r, "POST"); if (!Checked(r)) r.Ok(Save(r.Body)); return;
            case "/scene/load": Require(r, "POST"); if (!Checked(r)) r.Ok(LoadSceneFile(r.Body)); return;
            case "/prefab/instantiate": Require(r, "POST"); if (!Checked(r)) r.Ok(InstantiatePrefab(r.Body)); return;
            case "/camera/set": Require(r, "POST"); if (!Checked(r)) r.Ok(CameraSet(r.Body)); return;
            case "/camera/orbit": Require(r, "POST"); if (!Checked(r)) r.Ok(CameraOrbit(r.Body)); return;
            case "/sky/set": Require(r, "POST"); if (!Checked(r)) r.Ok(SkySet(r.Body)); return;
            case "/particle/spawn": Require(r, "POST"); if (!Checked(r)) r.Ok(ParticleSpawn(r.Body)); return;
            case "/texture/generate": Require(r, "POST"); if (!Checked(r)) r.Ok(TextureGenerate(r.Body)); return;
            case "/audio/synth": Require(r, "POST"); if (!Checked(r)) r.Ok(SynthAudio(r.Body)); return;
            case "/forma/build": Require(r, "POST"); if (!Checked(r)) r.Ok(FormaBuild(r.Body)); return;
            case "/forma/preview": Require(r, "POST"); if (!Checked(r)) r.Ok(FormaPreview(r.Body)); return;
            case "/rig/create": Require(r, "POST"); if (!Checked(r)) r.Ok(RigCreate(r.Body)); return;
            case "/rig/play": Require(r, "POST"); if (!Checked(r)) r.Ok(RigPlay(r.Body)); return;
            case "/rig/attach": Require(r, "POST"); if (!Checked(r)) r.Ok(RigAttach(r.Body)); return;
            case "/rig/export": Require(r, "POST"); if (!Checked(r)) r.Ok(RigExport(r.Body)); return;
            case "/" or "/help": Require(r, "GET"); r.Ok(Help()); return;
            case "/status": Require(r, "GET"); r.Ok(Status(r)); return;
            case "/logs": Require(r, "GET"); r.Ok(Logs(r)); return;
            case "/screenshot": Require(r, "GET"); QueueCapture(r); return;
            case "/scene": Require(r, "POST"); r.Ok(Batch(r, SceneAction)); return;
            case "/ui": Require(r, "POST"); r.Ok(Batch(r, UiAction)); return;
            case "/mesh": Require(r, "POST"); r.Ok(Batch(r, MeshAction)); return;
            case "/anim": Require(r, "POST"); r.Ok(Batch(r, AnimAction)); return;
            case "/script": Require(r, "POST"); r.Ok(Batch(r, ScriptAction)); return;
            default: throw new ApiException(404, $"Ruta desconocida: {r.Method} {r.Path}. Consulta GET /commands");
        }
    }

    static void Require(ApiRequest r, string method)
    {
        if (r.Method != method) throw new ApiException(405, $"{r.Path} solo acepta {method}");
    }

    static bool Checked(ApiRequest r)
    {
        var spec = CommandCatalog.Check(r.Path, r.Body);
        if (!r.QFlag("validate")) return false;
        r.Ok(new { valid = true, command = spec.Name });
        return true;
    }

    static object Batch(ApiRequest r, Func<JsonElement, object?> action)
    {
        var body = r.Body;
        bool validateOnly = r.QFlag("validate");
        if (!body.Has("batch", out var list))
        {
            var spec = CommandCatalog.Check(r.Path, body);
            return validateOnly ? new { valid = true, command = spec.Name } : action(body) ?? new { done = true };
        }
        if (list.ValueKind != JsonValueKind.Array) throw JsonUtil.Bad("batch", "una lista de acciones");

        var specs = new List<CommandSpec>();
        foreach (var item in list.EnumerateArray())
        {
            try { specs.Add(CommandCatalog.Check(r.Path, item)); }
            catch (ApiError ex) { throw ex.With($"batch[{specs.Count}]: ", null, new { batchIndex = specs.Count, executed = 0 }); }
        }
        if (validateOnly) return new { valid = true, commands = specs.Select(s => s.Name).ToArray() };

        var results = new List<object?>();
        foreach (var item in list.EnumerateArray())
        {
            int i = results.Count;
            try { results.Add(action(item)); }
            catch (Exception ex) { throw ApiError.From(ex).With($"batch[{i}] ({specs[i].Name}): ", specs[i], new { batchIndex = i, executed = i }); }
        }
        return new { count = results.Count, results };
    }

    object Help() => new
    {
        engine = "OneScript Engine",
        phase = 5,
        endpoints = new Dictionary<string, string>
        {
            ["GET /commands"] = "Catalogo completo con parametros, rangos y ejemplos (?name=, ?endpoint=)",
            ["GET /scene/state"] = "Entidades con componentes y material, camara, playState, FPS y ultimos errores (?details=true, ?entity=, ?errors=10)",
            ["POST /viewport/capture"] = "{name, includeBase64, width, height, showGizmos} -> filePath + imageBase64",
            ["POST /scene/raycast"] = "{origin, direction, maxDistance, ignore} -> hit, entityName, point, normal, distance",
            ["POST /scene/save"] = "{path, name}",
            ["POST /scene/load"] = "{path}",
            ["POST /prefab/instantiate"] = "{path, name, position, rotation, scale, parent}",
            ["POST /camera/set"] = "{position, lookAt, fov, mode: orbital|free|follow|cutscene, targetEntity, distance, offset, smoothSpeed, scope, release}",
            ["POST /camera/orbit"] = "{target, yaw, pitch, distance, fov, scope}",
            ["POST /sky/set"] = "{preset: day|sunset|night, zenith, horizon, ground, sunDirection, sunColor, sunSize, glow, stars, shadows, post}",
            ["POST /particle/spawn"] = "{preset, position | entity, direction, scale, count, duration, rate, lifetime, speed, gravity, colors, sizes, additive}",
            ["POST /texture/generate"] = "{preset, name, size, seed, scale, colorA, colorB, normalMap, save, entity, tiling}",
            ["POST /audio/synth"] = "{preset | wave, frequency, frequencySlide, attack, decay, sustain, hold, release, lowPass, name, save, play}",
            ["POST /forma/build"] = "{forma: 'box(2,1,1) | bevel(0.05) | cut(cylinder(0.3,3))', name, save, spawn, preview, wireframe, includeBase64} modelado parametrico -> Models/<name>.glb",
            ["POST /forma/preview"] = "{forma, wireframe, includeBase64} -> 4 vistas con cotas, sin tocar la escena",
            ["POST /rig/create"] = "{entity, preset: anime|chibi|heroic, height, colors, position, controller} personaje de 18 huesos con AnimatorRig18",
            ["POST /rig/play"] = "{entity, clip: auto|idle|walk|run|jump|attack|<guardado>|{tracks}, fade, loop, speed}",
            ["POST /rig/attach"] = "{entity, bone: 'Hand_R', item | model, position, rotation, scale}",
            ["POST /rig/export"] = "{entity | preset, name} -> .glb con skinning y 5 animaciones",
            ["GET /status"] = "FPS, frametime, RAM, modo, draw calls, sistemas y entidades (?entities=false para omitirlas)",
            ["GET /logs"] = "Ultimos logs (?since=id&level=info|warn|error&limit=50)",
            ["GET /screenshot"] = "Captura a Project/Captures/<name>.png (?clean=true sin paneles ni gizmos, ?name=shot)",
            ["POST /scene"] = "action: spawn | update | delete | clear | get | list | load | save | save_prefab | environment | camera | input_map | emit | play | stop | pause | resume | step | select | editor_camera | view | terrain | instancing | physics | raycast | input | nav | particles | audio. Atajos de componente en spawn/update: motor, rigidbody, collider, navAgent, emitter, audio, terrain, scatter, rig, animator, camera. Acepta {batch:[...]}",
            ["POST /ui"] = "action: create | update | delete | clear | list | save | load. type: panel | text | bar | image | button (canvas; emite 'ui:<id>' y 'ui:click') o joystick | button con 'input' (control tactil)",
            ["POST /mesh"] = "Receta JSON {name, parts:[{type, position, rotation, scale, color, bevel, ...}], shading, outline, preview, spawn} -> Models/<name>.glb + Previews/<name>.png",
            ["POST /anim"] = "action: rig | play | stop | save | attach | list | get. Clips .anim.json con tracks (keyframes) o steps (poses) y events",
            ["POST /script"] = "action: write {name, code?} (sin code crea plantilla) | compile | list | get {name} | delete {name} | attach {entity, script, fields} | detach {entity, script}. Clases que heredan de ScriptBehaviour en Project/Scripts/*.cs, recarga en caliente"
        },
        primitives = AssetCache.Primitives,
        meshParts = ProceduralBuilder.PartTypes,
        shadings = Enum.GetNames<Shading>().Select(s => s.ToLowerInvariant()).ToArray(),
        rigBones = RigLayout.Bones,
        rig18Bones = Rig18.Bones,
        formaOperations = FormaParser.Operations.Select(o => $"{o.Name}({o.Signature}): {o.Help}").ToArray(),
        rigSockets = RigLayout.Sockets.Select(s => s.Name).ToArray(),
        particlePresets = _engine.Particles.Presets.Select(p => p.Name).ToArray(),
        components = ComponentFactory.Types.ToArray()
    };

    object Status(ApiRequest r)
    {
        bool withEntities = r.Q("entities") is not ("false" or "0");
        var renderer = _engine.Renderer;
        return new
        {
            fps = _engine.Fps,
            frameTimeMs = MathF.Round(_engine.FrameTimeMs, 2),
            ramMB = MathF.Round(GC.GetTotalMemory(false) / 1048576f, 1),
            workingSetMB = MathF.Round(System.Environment.WorkingSet / 1048576f, 1),
            gcCollections = new[] { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) },
            mode = _editor?.Mode.ToString() ?? "Runtime",
            simulating = _engine.Simulating,
            playState = _engine.PlayState,
            drawCalls = renderer.DrawCalls,
            visible = renderer.Visible,
            culled = renderer.Culled,
            shadowCasters = renderer.ShadowsActive ? renderer.ShadowCasters : 0,
            postProcess = _engine.Environment.Post.Enabled && renderer.Offscreen,
            viewport = new[] { _engine.ViewWidth, _engine.ViewHeight },
            scene = Scene.Name,
            scenePath = _editor?.ScenePath,
            project = _engine.Paths.Root,
            selected = _editor?.Selected?.Name,
            entityCount = Scene.Count,
            assets = new { models = _engine.Assets.ModelCount, textures = _engine.Assets.TextureCount, sounds = _engine.Assets.SoundCount },
            timers = _engine.Scheduler.Count,
            touchControls = _engine.Input.TouchControls.Count,
            systems = new
            {
                physics = new { bodies = _engine.Physics.BodyCount, contacts = _engine.Physics.ContactCount, triggers = _engine.Physics.TriggerCount },
                terrain = new { active = _engine.Terrain.Active?.Entity.Name, chunks = _engine.Terrain.LoadedChunks, pending = _engine.Terrain.PendingChunks },
                instancing = new { batches = _engine.Instancing.Items.Count, instances = _engine.Instancing.TotalInstances, visible = _engine.Instancing.VisibleInstances },
                nav = new { ready = _engine.Nav.Ready, size = new[] { _engine.Nav.Width, _engine.Nav.Depth }, blocked = _engine.Nav.BlockedCount },
                particles = _engine.Particles.Count,
                audio = new { available = _engine.Audio.Available, voices = _engine.Audio.ActiveVoices, music = _engine.Audio.MusicPath },
                ui = _engine.Canvas.Elements.Count,
                scripts = _scripts == null ? null : new { ok = _scripts.Last.Ok, types = _scripts.Types.Count }
            },
            camera = CameraInfo(),
            entities = withEntities ? Scene.Entities.Select(Info).ToArray() : null
        };
    }

    object CameraInfo()
    {
        var c = _engine.CurrentCamera;
        var game = _engine.Cameras.Camera;
        bool fromGame = _engine.Cameras.Active != null && c.Position == game.Position && c.Target == game.Target;
        return new
        {
            position = JsonUtil.Arr(c.Position),
            target = JsonUtil.Arr(c.Target),
            fov = c.FovY,
            source = fromGame ? _engine.Cameras.Active!.Entity.Name : "editor",
            gameCamera = _engine.Cameras.Active?.Entity.Name
        };
    }

    static object Info(Entity e) => new
    {
        id = e.Id,
        name = e.Name,
        parent = e.Parent?.Name,
        active = e.Active,
        tag = e.Tag,
        layer = e.Layer,
        position = JsonUtil.Arr(e.Position),
        rotation = JsonUtil.Arr(e.EulerAngles),
        scale = JsonUtil.Arr(e.Scale),
        world = JsonUtil.Arr(e.WorldPosition),
        components = e.Components.Select(c => c.TypeName).ToArray()
    };

    static object Logs(ApiRequest r)
    {
        long since = long.TryParse(r.Q("since"), out long s) ? s : 0;
        int limit = int.TryParse(r.Q("limit"), out int l) ? Math.Clamp(l, 1, 500) : 50;
        LogLevel? level = r.Q("level") is { Length: > 0 } lv
            ? Enum.TryParse<LogLevel>(lv, true, out var parsed) ? parsed : throw new ArgumentException("level debe ser info, warn, error o mcp")
            : null;
        var entries = Log.Since(since, level, limit, false);
        return new
        {
            last = Log.LastId,
            logs = entries.Select(e => new { id = e.Id, time = e.Time.ToString("HH:mm:ss.fff"), level = e.Level.ToString().ToLowerInvariant(), message = e.Message }).ToArray()
        };
    }

    object? SceneAction(JsonElement j)
    {
        string action = j.Str("action").ToLowerInvariant();
        switch (action)
        {
            case "spawn": return Spawn(j);
            case "update":
            {
                var e = Target(j);
                Scene.ApplyEntityJson(e, j);
                return Info(e);
            }
            case "delete":
            {
                var e = Target(j);
                string name = e.Name;
                Scene.Destroy(e);
                return new { deleted = name };
            }
            case "clear":
            {
                int n = Scene.Count;
                Scene.Clear();
                if (j.Flag("resetEnvironment")) _engine.Environment.Reset();
                return new { cleared = n };
            }
            case "get":
            {
                var e = Target(j);
                using var doc = JsonDocument.Parse(Scene.SerializeEntity(e));
                return new { entity = doc.RootElement.Clone(), world = JsonUtil.Arr(e.WorldPosition) };
            }
            case "list": return Scene.Entities.Select(Info).ToArray();
            case "load": return Load(j);
            case "save": return Save(j);
            case "save_prefab":
            {
                var e = Target(j);
                string full = _engine.Paths.Resolve(j.Str("path", $"Prefabs/{ProjectPaths.SafeName(e.Name)}.prefab.json"), ".prefab.json");
                Scene.SavePrefabFile(e, full);
                return new { path = full, relative = _engine.Paths.Relative(full) };
            }
            case "environment":
            {
                var env = j.Has("environment", out var inner) ? inner : j;
                _engine.Environment.Read(env);
                return JsonDocument.Parse(JsonUtil.Write(w => { w.WriteStartObject(); _engine.Environment.Write(w); w.WriteEndObject(); })).RootElement.Clone();
            }
            case "camera": return Camera(j);
            case "editor_camera":
            {
                if (_editor == null) throw new InvalidOperationException("No hay editor en modo runtime");
                var cam = _editor.Camera;
                cam.Set(j.Vec3("position", cam.Position), j.Vec3("target", cam.Position + cam.Forward));
                if (j.Has("fov")) cam.Fov = Math.Clamp(j.Num("fov"), 10, 120);
                if (j.Has("focus")) cam.Focus(EntityBounds(Scene.Require(j.Str("focus"))));
                return new { position = JsonUtil.Arr(cam.Position), forward = JsonUtil.Arr(cam.Forward) };
            }
            case "input_map":
            {
                _engine.Input.LoadMap(j.Has("map", out var map) ? map : j);
                return _engine.Input.Describe();
            }
            case "emit":
            {
                string evt = j.Str("event");
                if (evt.Length == 0) throw new ArgumentException("Falta 'event'");
                object? payload = j.Has("payload", out var p) ? p.Clone() : null;
                _engine.Events.Emit(evt, payload);
                return new { emitted = evt };
            }
            case "play":
                if (_editor != null) _editor.Play();
                else _engine.SetSimulating(true);
                return new { mode = _editor?.Mode.ToString() ?? "Runtime", simulating = _engine.Simulating };
            case "stop":
                if (_editor != null) _editor.Stop();
                else _engine.SetSimulating(false);
                return new { mode = _editor?.Mode.ToString() ?? "Runtime", simulating = _engine.Simulating };
            case "pause":
            case "resume":
                _engine.SetPaused(action == "pause");
                return new { playState = _engine.PlayState };
            case "step":
            {
                int frames = j.Int("frames", 1);
                _engine.StepFrames(frames);
                return new { playState = _engine.PlayState, frames };
            }
            case "select":
            {
                if (_editor == null) throw new InvalidOperationException("No hay editor en modo runtime");
                var e = j.Has("name") || j.Has("id") ? Target(j) : null;
                _editor.Select(e);
                return new { selected = e?.Name };
            }
            case "undo":
            case "redo":
            {
                if (_editor == null) throw new InvalidOperationException("No hay editor en modo runtime");
                if (_editor.Mode == EditorMode.Play) throw new InvalidOperationException($"{action} requiere Edit");
                string? done = action == "undo" ? _editor.Undo() : _editor.Redo();
                var history = _editor.Edits.History;
                return new { applied = done, undo = history.UndoCount, redo = history.RedoCount, dirty = history.Dirty };
            }
            case "open_code":
            {
                if (_editor == null) throw new InvalidOperationException("No hay editor en modo runtime");
                var doc = _editor.Code.Open(j.Str("path"), j.Int("line"));
                return new { path = doc.Rel, lines = doc.Buffer.Lines.Count, dirty = doc.Buffer.Dirty };
            }
            case "view":
            {
                if (_editor == null) throw new InvalidOperationException("No hay editor en modo runtime");
                if (j.Has("preset")) _editor.Preset = j.Str("preset").ToLowerInvariant() switch
                {
                    "pc" => ViewPreset.PC,
                    "16:9" or "mobile16x9" => ViewPreset.Mobile16x9,
                    "20:9" or "mobile20x9" => ViewPreset.Mobile20x9,
                    _ => throw JsonUtil.Bad("preset", "pc, 16:9 o 20:9")
                };
                if (j.Has("gizmos")) DebugDraw.Enabled = j.Flag("gizmos");
                if (j.Has("platform")) _engine.Input.Platform = Enum.Parse<PlatformMode>(j.Str("platform"), true);
                if (j.Has("tool")) _editor.Gizmo.Mode = Enum.Parse<GizmoMode>(j.Str("tool"), true);
                if (j.Has("space")) _editor.Gizmo.Local = j.Str("space").Equals("local", StringComparison.OrdinalIgnoreCase);
                return new
                {
                    preset = _editor.Preset.ToString(),
                    gizmos = DebugDraw.Enabled,
                    platform = _engine.Input.Platform.ToString(),
                    tool = _editor.Gizmo.Mode.ToString().ToLowerInvariant(),
                    space = _editor.Gizmo.Local ? "local" : "global"
                };
            }
            case "input":
            {
                if (!_engine.Simulating) throw new InvalidOperationException("input requiere Play");
                float seconds = j.Num("seconds", 0.2f);
                j.Has("values", out var values);
                var sent = new List<string>();
                foreach (var p in values.EnumerateObject())
                {
                    _engine.Input.Simulate(p.Name, values.Num(p.Name), seconds);
                    sent.Add(p.Name);
                }
                return new { simulated = sent, seconds };
            }
            case "gizmos":
                DebugDraw.Enabled = j.Flag("enabled", !DebugDraw.Enabled);
                return new { gizmos = DebugDraw.Enabled };
            case "terrain":
                return TerrainAction(j);
            case "instancing":
                return InstancingAction(j);
            case "physics":
            {
                var ph = _engine.Physics;
                if (j.Has("gravity")) ph.Gravity = j.Vec3("gravity", ph.Gravity);
                ph.Enabled = j.Flag("enabled", ph.Enabled);
                return new { enabled = ph.Enabled, gravity = JsonUtil.Arr(ph.Gravity), bodies = ph.BodyCount, contacts = ph.ContactCount, triggers = ph.TriggerCount };
            }
            case "raycast": return Raycast(j);
            case "nav":
                return NavAction(j);
            case "particles":
                return ParticlesAction(j);
            case "audio":
                return AudioAction(j);
            case "":
                throw new ArgumentException("Falta 'action' (consulta GET /help)");
            default:
                throw new ArgumentException($"Accion desconocida en /scene: '{action}'");
        }
    }

    object Raycast(JsonElement j)
    {
        Scene.UpdateTransforms();
        var dir = j.Vec3("direction", -Vector3.UnitY);
        if (dir.LengthSquared() < 1e-10f) throw new ArgumentException("'direction' no puede ser cero");
        Entity? ignore = j.Has("ignore") ? Scene.Require(j.Str("ignore")) : null;
        bool hit = _engine.Physics.Raycast(j.Vec3("origin", Vector3.Zero), dir, j.Num("maxDistance", 1000f), out var h, ignore, j.Flag("triggers"));
        string? name = hit ? h.Entity?.Name ?? "terrain" : null;
        return new
        {
            hit,
            entityName = name,
            entity = name,
            point = hit ? JsonUtil.Arr(h.Point) : null,
            normal = hit ? JsonUtil.Arr(h.Normal) : null,
            distance = hit ? h.Distance : 0
        };
    }

    object Save(JsonElement j)
    {
        string rel = j.Str("path", _editor?.ScenePath ?? $"Scenes/{Scene.Name}.scene.json");
        if (j.Has("name")) Scene.Name = j.Str("name");
        string full = _editor != null ? _editor.SaveScene(rel) : SaveRuntime(rel);
        return new { path = full, relative = _engine.Paths.Relative(full), entities = Scene.Count };
    }

    object LoadSceneFile(JsonElement j)
    {
        if (!j.Str("path").EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase)) throw JsonUtil.Bad("path", "un archivo .scene.json (usa prefab_instantiate para prefabs)");
        return Load(j);
    }

    object InstantiatePrefab(JsonElement j)
    {
        Entity? parent = j.Has("parent") ? Scene.Require(j.Str("parent")) : null;
        var root = Scene.InstantiateFile(_engine.Paths.Resolve(j.Str("path"), ".prefab.json"), parent,
            j.Has("position") ? j.Vec3("position", Vector3.Zero) : null, j.Has("name") ? j.Str("name") : null);
        if (j.Has("rotation")) root.Rotation = j.Rot("rotation", root.Rotation);
        if (j.Has("scale")) root.Scale = j.Scale3("scale", root.Scale);
        Scene.UpdateTransforms();
        return new { entity = Info(root), entities = Scene.Entities.Count(e => IsWithin(e, root)) };
    }

    object Spawn(JsonElement j)
    {
        string? requested = j.Has("name") ? j.Str("name").Trim() : null;
        if (requested is { Length: > 0 } && Scene.Exists(requested))
            throw new InvalidOperationException($"Ya existe una entidad '{requested}' (usa action:update o otro nombre)");
        string baseName = requested is { Length: > 0 } ? requested
            : j.Has("primitive") ? j.Str("primitive")
            : j.Has("model") ? Path.GetFileNameWithoutExtension(j.Str("model"))
            : "Entity";
        var e = Scene.Create(baseName);
        try
        {
            Scene.ApplyEntityJson(e, j);
        }
        catch
        {
            Scene.Destroy(e);
            throw;
        }
        return Info(e);
    }

    object Load(JsonElement j)
    {
        string rel = j.Str("path");
        if (rel.Length == 0) throw new ArgumentException("Falta 'path'");
        if (rel.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase))
        {
            if (_editor != null) _editor.LoadScene(rel);
            else Scene.LoadFile(_engine.Paths.Resolve(rel, ".scene.json"));
            return new { scene = Scene.Name, entities = Scene.Count };
        }
        if (rel.EndsWith(".prefab.json", StringComparison.OrdinalIgnoreCase))
        {
            Entity? parent = j.Has("parent") ? Scene.Require(j.Str("parent")) : null;
            var root = Scene.InstantiateFile(_engine.Paths.Resolve(rel, ".prefab.json"), parent,
                j.Has("position") ? j.Vec3("position", Vector3.Zero) : null, j.Has("name") ? j.Str("name") : null);
            Scene.ApplyEntityJson(root, WithoutKeys(j, "name", "parent", "position", "path", "action"));
            return Info(root);
        }
        if (AssetCache.ModelExtensions.Any(x => rel.EndsWith(x, StringComparison.OrdinalIgnoreCase)))
        {
            using var doc = JsonDocument.Parse(JsonUtil.Write(w =>
            {
                w.WriteStartObject();
                foreach (var p in j.EnumerateObject())
                    if (p.Name is not ("path" or "action")) p.WriteTo(w);
                w.WriteString("model", rel);
                w.WriteEndObject();
            }));
            return Spawn(doc.RootElement.Clone());
        }
        throw new ArgumentException("load admite .scene.json, .prefab.json, .glb, .gltf u .obj");
    }

    static JsonElement WithoutKeys(JsonElement j, params string[] keys)
    {
        using var doc = JsonDocument.Parse(JsonUtil.Write(w =>
        {
            w.WriteStartObject();
            foreach (var p in j.EnumerateObject())
                if (!keys.Contains(p.Name)) p.WriteTo(w);
            w.WriteEndObject();
        }));
        return doc.RootElement.Clone();
    }

    string SaveRuntime(string rel)
    {
        string full = _engine.Paths.Resolve(rel, ".scene.json");
        Scene.SaveFile(full);
        return full;
    }

    object Camera(JsonElement j)
    {
        if (j.Has("shake", out var shake))
            _engine.Cameras.Shake(shake.Num("intensity", 0.3f), shake.Num("duration", 0.3f));
        if (j.Has("fovKick", out var kick))
            _engine.Cameras.FovKick(kick.Num("amount", 8f), kick.Num("duration", 0.3f));

        if (j.Has("name") || j.Has("id"))
        {
            var e = Target(j);
            var settings = j.Has("settings", out var s) ? s : j;
            var cam = (CameraComponent)Scene.AddOrUpdateComponent(e, "Camera", settings);
            if (j.Has("position")) e.Position = j.Vec3("position", e.Position);
            if (j.Has("rotation")) e.Rotation = j.Rot("rotation", e.Rotation);
            return new { entity = e.Name, mode = cam.Mode.ToString(), priority = cam.Priority, active = _engine.Cameras.Active == cam };
        }
        return CameraInfo();
    }

    Entity Target(JsonElement j)
    {
        if (j.Has("id")) return Scene.FindById(j.Int("id")) ?? throw new KeyNotFoundException($"No existe la entidad con id {j.Int("id")}");
        string name = j.Str("name");
        if (name.Length == 0) throw new ArgumentException("Falta 'name' o 'id' de la entidad");
        return Scene.Require(name);
    }

    static BoundingBox EntityBounds(Entity e)
    {
        if (e.GetComponent<MeshRenderer>() is { Asset: { } a })
            return MathUtil.TransformBounds(a.Bounds, a.BaseTransform * e.WorldMatrix);
        if (e.GetComponent<Collider>() is { } c) return c.WorldBounds;
        var p = e.WorldPosition;
        return new BoundingBox(p - new Vector3(0.5f), p + new Vector3(0.5f));
    }

    object MeshAction(JsonElement j)
    {
        string name = ProjectPaths.SafeName(j.Str("name", "mesh"));
        var recipe = j.Has("recipe", out var inner) ? inner : j;
        var data = ProceduralBuilder.Build(recipe);

        string glbRel = $"Models/{name}.glb";
        string glb = _engine.Paths.Resolve(glbRel, ".glb");
        GltfExporter.Export(data, glb, name);
        string recipePath = _engine.Paths.Resolve($"Models/{name}.mesh.json", ".mesh.json");
        SceneManager.WriteAtomic(recipePath, JsonSerializer.Serialize(recipe, new JsonSerializerOptions { WriteIndented = true }));
        bool reloaded = _engine.Assets.Reload(glbRel);

        var shading = j.Has("shading") ? MeshRenderer.ParseShading(j.Str("shading")) : Shading.Cel;
        float outline = Outline(j, 0.02f);
        var outlineColor = j.Col("outlineColor", Color.Black);

        string? png = null;
        if (j.Flag("preview", true))
        {
            png = Path.Combine(_engine.Paths.Previews, name + ".png");
            QuadViewRenderer.Render(data, _engine.Shaders, png, shading, outline, outlineColor, j.Flag("wireframe"));
        }

        object? entity = null;
        if (j.Flag("spawn"))
        {
            entity = SpawnModel(j, name, glbRel, shading, outline, outlineColor);
        }

        var b = data.Bounds;
        Log.Info($"Malla '{name}' generada: {data.TriangleCount} triangulos");
        return new
        {
            name,
            glb,
            glbRelative = glbRel,
            png,
            pngRelative = png != null ? _engine.Paths.Relative(png) : null,
            recipe = _engine.Paths.Relative(recipePath),
            triangles = data.TriangleCount,
            vertices = data.VertexCount,
            bounds = new { min = JsonUtil.Arr(b.Min), max = JsonUtil.Arr(b.Max), size = JsonUtil.Arr(b.Max - b.Min) },
            reloaded,
            entity
        };
    }

    static float Outline(JsonElement j, float def)
    {
        if (!j.Has("outline", out var o)) return def;
        return o.ValueKind switch
        {
            JsonValueKind.True => def > 0 ? def : 0.02f,
            JsonValueKind.False => 0f,
            _ => Math.Clamp(j.Num("outline"), 0f, 1f)
        };
    }

    object? AnimAction(JsonElement j)
    {
        string action = j.Str("action").ToLowerInvariant();
        var anims = _engine.Anims;
        if (Rig18Anim(action, j) is { } handled) return handled;
        switch (action)
        {
            case "rig":
            {
                string name = j.Str("entity", j.Str("name"));
                if (name.Length == 0) throw new ArgumentException("Falta 'entity' (nombre de la entidad del personaje)");
                var e = Scene.Find(name);
                bool created = e == null;
                e ??= Scene.Create(name);
                try
                {
                    if (j.Has("position")) e.Position = j.Vec3("position", e.Position);
                    if (j.Has("rotation")) e.Rotation = j.Rot("rotation", e.Rotation);
                    if (j.Has("scale")) e.Scale = j.Scale3("scale", e.Scale);
                    var rig = (UniversalRig)Scene.AddOrUpdateComponent(e, "Rig", j.Has("rig", out var rigCfg) ? rigCfg : j);
                    if (e.GetComponent<AnimPlayer>() == null || j.Has("animator"))
                        Scene.AddOrUpdateComponent(e, "Animator", j.Has("animator", out var an) ? an : default);
                    rig.EnsureBuilt();
                }
                catch
                {
                    if (created) Scene.Destroy(e);
                    throw;
                }
                return new
                {
                    entity = e.Name,
                    created,
                    bones = RigLayout.Bones.Select(b => e.GetComponent<UniversalRig>()!.Bone(b)?.Name).ToArray(),
                    sockets = RigLayout.Sockets.Select(s => s.Name).ToArray()
                };
            }
            case "play":
            {
                var e = Scene.Require(j.Str("entity"));
                if (e.GetComponent<UniversalRig>() == null) throw new InvalidOperationException($"'{e.Name}' no tiene Rig (usa action:rig primero)");
                var player = e.GetComponent<AnimPlayer>() ?? e.AddComponent(new AnimPlayer());
                if (!j.Has("clip", out var c)) throw new ArgumentException("Falta 'clip' (nombre, ruta Anims/x.anim.json u objeto inline)");
                var clip = c.ValueKind == JsonValueKind.Object ? anims.Register(c, "inline") : anims.Get(c.GetString() ?? "");
                player.Play(clip, j.Has("loop") ? j.Flag("loop") : null, j.Num("fade", 0.08f), j.Num("speed", 1f));
                return new { entity = e.Name, clip = clip.Name, duration = clip.Duration, loop = j.Has("loop") ? j.Flag("loop") : clip.Loop, events = clip.Events.Length, simulating = _engine.Simulating };
            }
            case "stop":
            {
                var e = Scene.Require(j.Str("entity"));
                e.GetComponent<AnimPlayer>()?.Stop(j.Num("fade", 0.12f));
                return new { entity = e.Name, stopped = true };
            }
            case "save":
            {
                string name = j.Str("name");
                if (name.Length == 0) throw new ArgumentException("Falta 'name'");
                if (!j.Has("clip", out var clipJson)) throw new ArgumentException("Falta 'clip' con tracks o steps");
                string full = anims.Save(name, clipJson);
                var clip = anims.Get(name);
                return new { path = full, relative = _engine.Paths.Relative(full), duration = clip.Duration, tracks = Math.Max(clip.Tracks.Count(t => t != null), clip.Tracks18.Count(t => t != null)), events = clip.Events.Length };
            }
            case "attach":
            {
                var owner = Scene.Require(j.Str("entity"));
                var rig = owner.GetComponent<UniversalRig>() ?? throw new InvalidOperationException($"'{owner.Name}' no tiene Rig");
                string socket = j.Str("socket");
                if (socket.Length == 0) throw new ArgumentException("Falta 'socket'");
                return AttachItem(j, socket, (item, position, rotation) => rig.Attach(item, socket, position, rotation));
            }
            case "list":
                return new { files = anims.List(), inline = anims.InlineNames.ToArray(), bones = RigLayout.Bones, sockets = RigLayout.Sockets.Select(s => s.Name).ToArray() };
            case "get":
            {
                var e = Scene.Require(j.Str("entity"));
                var p = e.GetComponent<AnimPlayer>();
                return new { entity = e.Name, hasRig = e.GetComponent<UniversalRig>() != null, current = p?.Current, time = p?.Time, weight = p?.Weight, speed = p?.MeasuredSpeed };
            }
            case "":
                throw new ArgumentException("Falta 'action' (rig | play | stop | save | attach | list | get)");
            default:
                throw new ArgumentException($"Accion desconocida en /anim: '{action}'");
        }
    }

    static JsonElement ToJson(Action<Utf8JsonWriter> body)
    {
        using var doc = JsonDocument.Parse(JsonUtil.Write(w =>
        {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }));
        return doc.RootElement.Clone();
    }

    static object UiInfo(UiElement e) => new { element = ToJson(e.Write), clicks = e.Clicks, hover = e.Hover, eventName = e.EventName };

    Entity EnsureEntity(JsonElement j, string key, string fallback, out bool created)
    {
        string name = j.Str(key, fallback);
        if (name.Length == 0) throw new ArgumentException($"Falta '{key}'");
        var e = Scene.Find(name);
        created = e == null;
        e ??= Scene.Create(name);
        if (j.Has("position")) e.Position = j.Vec3("position", e.Position);
        if (j.Has("rotation")) e.Rotation = j.Rot("rotation", e.Rotation);
        if (j.Has("scale")) e.Scale = j.Scale3("scale", e.Scale);
        return e;
    }

    object TerrainAction(JsonElement j)
    {
        string name = j.Str("entity", "Terrain");
        if (j.Has("enabled") && !j.Flag("enabled"))
        {
            if (Scene.Find(name) is { } old) Scene.Destroy(old);
            return new { removed = name };
        }
        var e = EnsureEntity(j, "entity", "Terrain", out bool created);
        TerrainComponent t;
        try { t = (TerrainComponent)Scene.AddOrUpdateComponent(e, "Terrain", j); }
        catch
        {
            if (created) Scene.Destroy(e);
            throw;
        }
        Scene.UpdateTransforms();
        return new
        {
            entity = e.Name,
            created,
            settings = ToJson(t.Settings.Write),
            heightAtOrigin = t.HeightAt(0, 0),
            chunks = _engine.Terrain.LoadedChunks,
            note = "Los chunks se generan en segundo plano alrededor de la camara"
        };
    }

    object InstancingAction(JsonElement j)
    {
        string name = j.Str("name", "Scatter");
        if (j.Flag("remove"))
        {
            if (Scene.Find(name) is { } old) Scene.Destroy(old);
            return new { removed = name };
        }
        var e = EnsureEntity(j, "name", "Scatter", out bool created);
        ScatterComponent s;
        try { s = (ScatterComponent)Scene.AddOrUpdateComponent(e, "Scatter", j); }
        catch
        {
            if (created) Scene.Destroy(e);
            throw;
        }
        return new { entity = e.Name, created, scatter = ToJson(s.Write), gpuInstancing = _engine.Shaders.InstancingReady };
    }

    object NavAction(JsonElement j)
    {
        var nav = _engine.Nav;
        string op = j.Str("op", "build").ToLowerInvariant();
        switch (op)
        {
            case "build":
            {
                nav.AgentRadius = j.Num("agentRadius", nav.AgentRadius);
                nav.AgentHeight = j.Num("agentHeight", nav.AgentHeight);
                nav.StepHeight = j.Num("stepHeight", nav.StepHeight);
                nav.MaxSlope = j.Num("maxSlope", nav.MaxSlope);
                nav.ShowDebug = j.Flag("debug", nav.ShowDebug);
                Scene.UpdateTransforms();
                nav.Build(j.Vec3("center", Vector3.Zero), j.Vec2("size", new Vector2(64, 64)), j.Num("cellSize", 0.5f));
                return new { width = nav.Width, depth = nav.Depth, cellSize = nav.CellSize, blocked = nav.BlockedCount, origin = JsonUtil.Arr(nav.Origin) };
            }
            case "path":
            {
                var path = new List<Vector3>();
                bool ok = nav.FindPath(j.Vec3("from", Vector3.Zero), j.Vec3("to", Vector3.Zero), path);
                return new { found = ok, points = path.Select(JsonUtil.Arr).ToArray() };
            }
            case "move":
            {
                var e = Scene.Require(j.Str("entity"));
                var agent = e.GetComponent<OneScript.Navigation.NavAgent>() ?? e.AddComponent(new OneScript.Navigation.NavAgent());
                agent.Read(j);
                bool ok = true;
                if (j.Has("target")) agent.Target = j.Str("target");
                else if (j.Has("to"))
                {
                    agent.Target = "";
                    ok = agent.SetDestination(j.Vec3("to", Vector3.Zero));
                }
                else throw new ArgumentException("Indica 'to' [x,y,z] o 'target' (entidad a seguir)");
                return new { entity = e.Name, found = ok, target = agent.Target, waypoints = agent.Path.Select(JsonUtil.Arr).ToArray(), simulating = _engine.Simulating };
            }
            case "stop":
            {
                var e = Scene.Require(j.Str("entity"));
                if (e.GetComponent<OneScript.Navigation.NavAgent>() is { } agent)
                {
                    agent.Target = "";
                    agent.Stop();
                }
                return new { entity = e.Name, stopped = true };
            }
            case "debug":
                nav.ShowDebug = j.Flag("enabled", !nav.ShowDebug);
                return new { debug = nav.ShowDebug };
            case "clear":
                nav.Clear();
                return new { cleared = true };
            default:
                throw JsonUtil.Bad("op", "build, path, move, stop, debug o clear");
        }
    }

    object ParticlesAction(JsonElement j)
    {
        var ps = _engine.Particles;
        string op = j.Str("op", "burst").ToLowerInvariant();
        switch (op)
        {
            case "burst":
            {
                string preset = j.Str("preset", "spark");
                var pos = j.Vec3("position", Vector3.Zero);
                if (j.Has("entity")) pos = Vector3.Transform(j.Vec3("offset", Vector3.Zero), Scene.Require(j.Str("entity")).WorldMatrix);
                Vector3? dir = j.Has("direction") ? j.Vec3("direction", Vector3.UnitY) : null;
                Color? color = j.Has("color") ? j.Col("color", Color.White) : null;
                int n = ps.Burst(preset, pos, dir, j.Num("scale", 1f), j.Int("count", -1), color);
                return new { preset, emitted = n, alive = ps.Count };
            }
            case "define":
            {
                var p = ps.Define(j.Str("name"), j.Has("preset", out var data) && data.ValueKind == JsonValueKind.Object ? data : j);
                return new { preset = ToJson(p.Write) };
            }
            case "emitter":
            {
                var e = Scene.Require(j.Str("entity"));
                var c = (ParticleEmitter)Scene.AddOrUpdateComponent(e, "ParticleEmitter", j);
                return new { entity = e.Name, emitter = ToJson(c.Write) };
            }
            case "list":
                return new { presets = ps.Presets.Select(p => ToJson(p.Write)).ToArray(), alive = ps.Count, capacity = ParticleSystem.Capacity };
            case "clear":
                ps.Clear();
                return new { cleared = true };
            default:
                throw JsonUtil.Bad("op", "burst, define, emitter, list o clear");
        }
    }

    object AudioAction(JsonElement j)
    {
        var audio = _engine.Audio;
        string op = j.Str("op", "play").ToLowerInvariant();
        switch (op)
        {
            case "play":
            {
                string clip = j.Str("clip");
                if (clip.Length == 0) throw new ArgumentException("Falta 'clip' (ruta en Audio/)");
                Entity? follow = j.Has("entity") ? Scene.Require(j.Str("entity")) : null;
                Vector3? pos = j.Has("position") ? j.Vec3("position", Vector3.Zero) : null;
                int id = audio.Play(clip, pos, j.Num("volume", 1f), j.Num("pitch", 1f), j.Flag("loop"), follow, j.Num("minDistance", 2f), j.Num("maxDistance", 40f));
                return new { id, available = audio.Available };
            }
            case "stop":
                return new { stopped = audio.Stop(j.Int("id")) };
            case "stopall":
                audio.StopAll();
                return new { stopped = true };
            case "music":
                audio.PlayMusic(j.Str("clip"), j.Flag("loop", true), j.Num("fade", 1f));
                return new { music = audio.MusicPath, available = audio.Available };
            case "stopmusic":
                audio.StopMusic();
                return new { stopped = true };
            case "volume":
                audio.MasterVolume = Math.Clamp(j.Num("master", audio.MasterVolume), 0f, 1f);
                audio.SfxVolume = Math.Clamp(j.Num("sfx", audio.SfxVolume), 0f, 1f);
                audio.MusicVolume = Math.Clamp(j.Num("music", audio.MusicVolume), 0f, 1f);
                return new { master = audio.MasterVolume, sfx = audio.SfxVolume, music = audio.MusicVolume };
            case "list":
            {
                string folder = Path.Combine(_engine.Paths.Root, "Audio");
                var files = Directory.Exists(folder)
                    ? Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories).Where(f => AssetCache.SoundExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())).Select(_engine.Paths.Relative).ToArray()
                    : Array.Empty<string>();
                return new { files, voices = audio.ActiveVoices, music = audio.MusicPath, available = audio.Available };
            }
            default:
                throw JsonUtil.Bad("op", "play, stop, stopAll, music, stopMusic, volume o list");
        }
    }

    static object CompileInfo(ScriptCompileResult r) => new
    {
        compiled = r.Ok,
        ms = Math.Round(r.Milliseconds, 1),
        types = r.Types,
        files = r.Files,
        errors = r.Diagnostics.Where(d => d.Severity == "error").ToArray(),
        warnings = r.Diagnostics.Where(d => d.Severity != "error").ToArray(),
        migrated = r.Migrated,
        dropped = r.Dropped
    };

    static ApiError CompileError(ScriptCompileResult r, string prefix)
    {
        var errors = r.Diagnostics.Where(d => d.Severity == "error").ToArray();
        string first = errors.Length > 0 ? $": {errors[0].File}({errors[0].Line},{errors[0].Column}) {errors[0].Code}: {errors[0].Message}" : "";
        return new ApiError(422, ErrorCodes.RoslynCompileError, $"{prefix} con {errors.Length} error(es); sigue activa la version anterior{first}")
        {
            Diagnostics = errors.Select(d => new ApiDiagnostic(d.File, d.Line, d.Column, d.Code, d.Message, d.Severity)).ToArray(),
            Details = CompileInfo(r)
        };
    }

    object? ScriptAction(JsonElement j)
    {
        var host = _scripts ?? throw new NotImplementedException("ScriptHost no esta activo en este modo");
        string action = j.Str("action").ToLowerInvariant();
        switch (action)
        {
            case "write":
            case "create":
            {
                string name = j.Str("name");
                if (name.Length == 0) throw new ArgumentException("Falta 'name' (nombre de la clase/archivo)");
                if (action == "create" && File.Exists(host.PathFor(name))) throw new InvalidOperationException($"Ya existe Scripts/{Path.GetFileName(host.PathFor(name))} (usa action:write)");
                var result = host.Write(name, j.Has("code") ? j.Str("code") : null);
                if (!result.Ok) throw CompileError(result, $"Scripts/{Path.GetFileName(host.PathFor(name))} se guardo, pero la compilacion fallo");
                return new { path = _engine.Paths.Relative(host.PathFor(name)), result = CompileInfo(result) };
            }
            case "compile":
            {
                var result = host.Compile();
                return result.Ok ? CompileInfo(result) : throw CompileError(result, "La compilacion fallo");
            }
            case "list":
                return new { types = host.Types.Keys.OrderBy(k => k).ToArray(), last = CompileInfo(host.Last) };
            case "get":
            {
                string path = host.PathFor(j.Str("name"));
                if (!File.Exists(path)) throw new FileNotFoundException($"No existe {_engine.Paths.Relative(path)}");
                return new { path = _engine.Paths.Relative(path), code = File.ReadAllText(path) };
            }
            case "delete":
            {
                string name = j.Str("name");
                if (!host.Delete(name)) throw new FileNotFoundException($"No existe Scripts/{name}.cs");
                return new { deleted = name, result = CompileInfo(host.Last) };
            }
            case "attach":
            {
                var e = Scene.Require(j.Str("entity"));
                string script = j.Str("script");
                if (!host.Types.ContainsKey(script)) throw new KeyNotFoundException($"No hay un script compilado llamado '{script}' (tipos: {string.Join(", ", host.Types.Keys)})");
                var c = Scene.AddOrUpdateComponent(e, script, j.Has("fields", out var f) ? f : default);
                return new { entity = e.Name, script = c.TypeName, fields = ToJson(c.Write) };
            }
            case "detach":
            {
                var e = Scene.Require(j.Str("entity"));
                var c = e.GetComponent(j.Str("script")) ?? throw new KeyNotFoundException($"'{e.Name}' no tiene el script '{j.Str("script")}'");
                e.RemoveComponent(c);
                return new { entity = e.Name, detached = c.TypeName };
            }
            case "":
                throw new ArgumentException("Falta 'action' (write | create | compile | list | get | delete | attach | detach)");
            default:
                throw new ArgumentException($"Accion desconocida en /script: '{action}'");
        }
    }

    object? UiAction(JsonElement j)
    {
        string action = j.Str("action").ToLowerInvariant();
        var input = _engine.Input;
        switch (action)
        {
            case "create":
            case "update":
            {
                string type = j.Str("type").ToLowerInvariant();
                string id = j.Str("id");
                if (id.Length == 0) throw new ArgumentException("Falta 'id'");
                var existing = input.FindTouch(id);
                var canvas = _engine.Canvas;
                bool touch = type == "joystick" || (type == "button" && j.Has("input")) || (action == "update" && existing != null && canvas.Find(id) == null);
                if (!touch)
                {
                    if (action == "create")
                    {
                        if (existing != null) throw new InvalidOperationException($"Ya existe un control tactil '{id}'");
                        if (type.Length == 0) throw new ArgumentException("Falta 'type' (panel, text, bar, image, button o joystick)");
                        return UiInfo(canvas.Create(id, UiElement.ParseKind(type), j));
                    }
                    var el = canvas.Require(id);
                    canvas.Apply(el, j);
                    return UiInfo(el);
                }
                if (action == "create" && _engine.Canvas.Find(id) != null) throw new InvalidOperationException($"Ya existe un elemento de UI '{id}'");
                if (action == "create")
                {
                    if (existing != null) throw new InvalidOperationException($"Ya existe el control '{id}' (usa action:update)");
                    var c = new TouchControl { Id = id };
                    c.Read(j);
                    input.AddTouch(c);
                    return Touch(c);
                }
                if (existing == null) throw new KeyNotFoundException($"No existe el control '{id}'");
                existing.Read(j);
                return Touch(existing);
            }
            case "delete":
            {
                string id = j.Str("id");
                if (!input.RemoveTouch(id) && !_engine.Canvas.Remove(id)) throw new KeyNotFoundException($"No existe el control '{id}'");
                return new { deleted = id };
            }
            case "clear":
            {
                string scope = j.Str("scope", "all").ToLowerInvariant();
                int touch = 0, canvas = 0;
                if (scope is "all" or "touch")
                {
                    touch = input.TouchControls.Count;
                    input.ClearTouch();
                }
                if (scope is "all" or "canvas") canvas = _engine.Canvas.Clear();
                return new { cleared = touch + canvas, touch, canvas };
            }
            case "list":
                return new { touch = input.TouchControls.Select(Touch).ToArray(), canvas = _engine.Canvas.Elements.Select(UiInfo).ToArray() };
            case "save":
            {
                string full = _engine.Paths.Resolve($"Scenes/{ProjectPaths.SafeName(j.Str("name", "hud"))}.ui.json", ".ui.json");
                SceneManager.WriteAtomic(full, _engine.Canvas.Serialize());
                return new { path = _engine.Paths.Relative(full), elements = _engine.Canvas.Elements.Count };
            }
            case "load":
            {
                string full = _engine.Paths.Resolve($"Scenes/{ProjectPaths.SafeName(j.Str("name", "hud"))}.ui.json", ".ui.json");
                if (!File.Exists(full)) throw new FileNotFoundException($"No existe {_engine.Paths.Relative(full)}");
                using var doc = JsonDocument.Parse(File.ReadAllText(full));
                return new { path = _engine.Paths.Relative(full), elements = _engine.Canvas.Load(doc.RootElement) };
            }
            case "":
                throw new ArgumentException("Falta 'action' (create | update | delete | clear | list | save | load)");
            default:
                throw new ArgumentException($"Accion desconocida en /ui: '{action}'");
        }
    }

    static object Touch(TouchControl c) => new
    {
        id = c.Id,
        type = c.Kind.ToString().ToLowerInvariant(),
        anchor = JsonUtil.Arr(c.Anchor),
        radius = c.Radius,
        input = c.Input,
        axisX = c.AxisX,
        axisY = c.AxisY,
        floating = c.Floating,
        label = c.Label,
        color = JsonUtil.ToHex(c.Color),
        visible = c.Visible,
        pressed = c.Pressed,
        value = JsonUtil.Arr(c.Value)
    };
}
