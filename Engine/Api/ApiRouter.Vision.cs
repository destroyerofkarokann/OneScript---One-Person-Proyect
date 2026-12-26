using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using OneScript.Editor;
using OneScript.Graphics;
using Raylib_cs;
using CameraMode = OneScript.Core.CameraMode;

namespace OneScript.Api;

public sealed partial class ApiRouter
{
    const string ApiCameraName = "ApiCamera";
    const int ApiCameraPriority = 1000;

    sealed record Capture(ApiRequest Request, string Path, bool Clean, bool? Gizmos, int Width, int Height, bool Base64, bool Legacy);

    readonly List<Capture> _waiting = new();
    readonly List<Capture> _captures = new();
    bool? _gizmosBefore;

    static object Commands(ApiRequest r)
    {
        string name = r.Q("name") ?? "", endpoint = r.Q("endpoint") ?? "";
        var found = CommandCatalog.All
            .Where(c => name.Length == 0 || c.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
            .Where(c => endpoint.Length == 0 || c.Endpoint.Equals("/" + endpoint.Trim('/'), StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Describe()).ToArray();
        return new
        {
            count = found.Length,
            types = new
            {
                vec3 = "[x, y, z] o {x, y, z}",
                vec2 = "[x, y] o {x, y}",
                rotation = "[pitch, yaw, roll] en grados o cuaternion [x, y, z, w]",
                scale = "numero o [x, y, z]",
                color = "\"#RRGGBB\", \"#RRGGBBAA\" o [r, g, b, a]",
                rect = "[x, y, ancho, alto]"
            },
            notes = new[]
            {
                "Los endpoints con 'action' aceptan {batch:[...]}; el lote se valida entero antes de ejecutar",
                "?validate=true en un POST valida el payload sin ejecutarlo",
                "?timeoutMs=30000 amplia la espera del hilo principal (5000 por defecto)"
            },
            commands = found
        };
    }

    object SceneState(ApiRequest r)
    {
        bool details = r.QFlag("details");
        int errors = int.TryParse(r.Q("errors"), out int n) ? n : 10;
        IEnumerable<Entity> entities = Scene.Entities;
        if (r.Q("entity") is { Length: > 0 } only)
        {
            var root = Scene.Require(only);
            entities = entities.Where(e => IsWithin(e, root));
        }
        var list = entities.Select(e => StateOf(e, details)).ToArray();
        var recent = errors > 0 ? Log.Since(0, LogLevel.Error, errors).ToArray() : Array.Empty<LogEntry>();
        return new
        {
            scene = Scene.Name,
            scenePath = _editor?.ScenePath,
            playState = _engine.PlayState,
            time = Math.Round(_engine.Time, 3),
            frame = _engine.FrameCount,
            fps = _engine.Fps,
            frameTimeMs = MathF.Round(_engine.FrameTimeMs, 2),
            viewport = new[] { _engine.ViewWidth, _engine.ViewHeight },
            selected = _editor?.Selected?.Name,
            camera = CameraState(),
            entityCount = list.Length,
            entities = list,
            errors = recent.Select(e => new { id = e.Id, time = e.Time.ToString("HH:mm:ss.fff"), message = e.Message }).ToArray()
        };
    }

    static bool IsWithin(Entity e, Entity root)
    {
        for (Entity? x = e; x != null; x = x.Parent)
            if (x == root) return true;
        return false;
    }

    static object StateOf(Entity e, bool details)
    {
        var mesh = e.GetComponent<MeshRenderer>();
        return new
        {
            id = e.Id,
            name = e.Name,
            active = e.Active,
            parent = e.Parent?.Name,
            tag = e.Tag,
            position = JsonUtil.Arr(e.Position),
            rotation = JsonUtil.Arr(e.EulerAngles),
            scale = JsonUtil.Arr(e.Scale),
            worldPosition = JsonUtil.Arr(e.WorldPosition),
            components = details
                ? e.Components.Select(c => (object)new { type = c.TypeName, enabled = c.Enabled, data = ToJson(c.Write) }).ToArray()
                : e.Components.Select(c => (object)c.TypeName).ToArray(),
            materialSummary = mesh == null ? null : new
            {
                source = mesh.Source,
                shading = mesh.Shading.ToString().ToLowerInvariant(),
                color = JsonUtil.ToHex(mesh.Color),
                outline = mesh.Outline,
                rimIntensity = mesh.RimIntensity,
                texture = mesh.Texture.Length > 0 ? mesh.Texture : null,
                normalMap = mesh.NormalMap.Length > 0 ? mesh.NormalMap : null,
                transparent = mesh.IsTransparent,
                visible = mesh.Visible && mesh.Enabled
            }
        };
    }

    object CameraState()
    {
        var cam = EditorDrives ? _editor!.Camera.Camera : _engine.Cameras.Camera;
        var active = _engine.Cameras.Active;
        return new
        {
            source = EditorDrives ? "editor" : active?.Entity.Name ?? "default",
            position = JsonUtil.Arr(cam.Position),
            lookAt = JsonUtil.Arr(cam.Target),
            fov = cam.FovY,
            gameCamera = active == null ? null : new
            {
                entity = active.Entity.Name,
                mode = active.Mode.ToString().ToLowerInvariant(),
                target = active.Target,
                priority = active.Priority
            }
        };
    }

    bool EditorDrives => _editor != null && (_editor.Mode == EditorMode.Edit || !_engine.Cameras.HasActive);

    bool UseEditorCamera(JsonElement j)
    {
        switch (j.Str("scope", "auto").ToLowerInvariant())
        {
            case "editor":
                return _editor != null ? true : throw new InvalidOperationException("No hay editor en modo runtime: usa scope 'game'");
            case "game":
                return false;
            default:
                return _editor is { Mode: EditorMode.Edit };
        }
    }

    Vector3 ResolvePoint(JsonElement j, string key, out Entity? entity)
    {
        entity = null;
        if (!j.Has(key, out var v)) throw new ArgumentException($"Falta '{key}'");
        if (v.ValueKind != JsonValueKind.String) return v.ToVec3(key);
        entity = Scene.Require(v.GetString()!);
        return Center(entity);
    }

    static Vector3 Center(Entity e)
    {
        var b = EntityBounds(e);
        return (b.Min + b.Max) * 0.5f;
    }

    static Vector3 OrbitDirection(float yawDegrees, float pitchDegrees)
    {
        float yaw = yawDegrees * MathUtil.Deg2Rad, pitch = pitchDegrees * MathUtil.Deg2Rad;
        return new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
    }

    static Quaternion Facing(Vector3 direction)
    {
        var d = Vector3.Normalize(direction);
        return Quaternion.CreateFromYawPitchRoll(MathF.Atan2(d.X, d.Z), -MathF.Asin(Math.Clamp(d.Y, -1f, 1f)), 0);
    }

    CameraComponent ApiCamera(out Entity entity)
    {
        entity = Scene.Find(ApiCameraName) ?? Scene.Create(ApiCameraName);
        var cam = entity.GetComponent<CameraComponent>() ?? (CameraComponent)Scene.AddOrUpdateComponent(entity, "Camera", default);
        cam.Priority = ApiCameraPriority;
        cam.Enabled = true;
        cam.Glide = 0;
        cam.HasState = false;
        entity.Active = true;
        return cam;
    }

    object CameraSet(JsonElement j)
    {
        if (j.Flag("release"))
        {
            var old = Scene.Find(ApiCameraName);
            if (old != null) Scene.Destroy(old);
            return new { released = old != null };
        }

        Scene.UpdateTransforms();
        bool editor = UseEditorCamera(j);
        var current = EditorDrives ? _editor!.Camera.Camera : _engine.Cameras.Camera;
        string mode = j.Str("mode", "free").ToLowerInvariant();
        float fov = j.Num("fov", 60f);
        float smooth = j.Num("smoothSpeed", 8f);
        Entity? target = j.Has("targetEntity") ? Scene.Require(j.Str("targetEntity")) : null;
        if (target == null && mode is "follow" or "orbital")
            throw new ArgumentException($"mode '{mode}' necesita 'targetEntity'");

        Vector3 position, look;
        float yaw = 0, pitch = 0, distance = 0;
        var offset = j.Vec3("offset", new Vector3(0, 3, -6));
        if (mode == "follow")
        {
            look = j.Has("lookAt") ? ResolvePoint(j, "lookAt", out _) : Center(target!);
            position = target!.WorldPosition + Vector3.Transform(offset, target.WorldRotation);
        }
        else if (mode == "orbital")
        {
            look = Center(target!);
            var from = j.Vec3("position", current.Position) - look;
            distance = j.Num("distance", j.Has("position") ? Math.Clamp(from.Length(), 0.5f, 1000f) : 6f);
            var dir = from.LengthSquared() > 1e-6f ? Vector3.Normalize(from) : OrbitDirection(0, 20);
            yaw = MathF.Atan2(dir.X, dir.Z) / MathUtil.Deg2Rad;
            pitch = Math.Clamp(MathF.Asin(Math.Clamp(dir.Y, -1f, 1f)) / MathUtil.Deg2Rad, -89f, 89f);
            position = look + OrbitDirection(yaw, pitch) * distance;
        }
        else
        {
            position = j.Vec3("position", current.Position);
            look = j.Has("lookAt") ? ResolvePoint(j, "lookAt", out _)
                : target != null ? Center(target)
                : position + (current.Target - current.Position);
        }
        if (Vector3.DistanceSquared(position, look) < 1e-6f) throw new ArgumentException("'position' y 'lookAt' no pueden coincidir");

        if (editor)
        {
            _editor!.Camera.Set(position, look);
            _editor.Camera.Fov = fov;
            return Placed("editor", mode, position, look, fov);
        }

        var cam = ApiCamera(out var entity);
        cam.Fov = fov;
        cam.Smoothing = smooth;
        cam.AvoidCollisions = true;
        entity.Position = position;
        entity.Rotation = Facing(look - position);
        switch (mode)
        {
            case "follow":
                cam.Mode = CameraMode.Follow;
                cam.Target = target!.Name;
                cam.Offset = offset;
                cam.LookOffset = look - target.WorldPosition;
                break;
            case "orbital":
                cam.Mode = CameraMode.Orbit;
                cam.Target = target!.Name;
                cam.LookOffset = look - target.WorldPosition;
                cam.Yaw = yaw;
                cam.Pitch = pitch;
                cam.Distance = distance;
                break;
            default:
                cam.Mode = CameraMode.Fixed;
                cam.Target = "";
                cam.Glide = mode == "cutscene" ? smooth : 0;
                break;
        }
        return Placed(ApiCameraName, mode, position, look, fov);
    }

    object CameraOrbit(JsonElement j)
    {
        Scene.UpdateTransforms();
        bool editor = UseEditorCamera(j);
        var look = ResolvePoint(j, "target", out var target);
        float yaw = j.Num("yaw");
        float pitch = Math.Clamp(j.Num("pitch", 20f), -89f, 89f);
        float distance = j.Num("distance", 8f);
        var position = look + OrbitDirection(yaw, pitch) * distance;

        if (editor)
        {
            _editor!.Camera.Set(position, look);
            if (j.Has("fov")) _editor.Camera.Fov = j.Num("fov");
            return Placed("editor", "orbital", position, look, _editor.Camera.Fov);
        }

        float fov = j.Num("fov", _engine.Cameras.Active?.Fov ?? 60f);
        var cam = ApiCamera(out var entity);
        entity.Position = look;
        entity.Rotation = Quaternion.Identity;
        cam.Mode = CameraMode.Orbit;
        cam.Target = target?.Name ?? "";
        cam.LookOffset = target != null ? look - target.WorldPosition : Vector3.Zero;
        cam.Yaw = yaw;
        cam.Pitch = pitch;
        cam.Distance = distance;
        cam.Fov = fov;
        cam.AvoidCollisions = false;
        return Placed(ApiCameraName, "orbital", position, look, fov);
    }

    static object Placed(string camera, string mode, Vector3 position, Vector3 look, float fov) =>
        new { camera, mode, position = JsonUtil.Arr(position), lookAt = JsonUtil.Arr(look), fov };

    string CapturePath(string name)
    {
        name = ProjectPaths.SafeName(name);
        if (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return Path.Combine(_engine.Paths.Captures, name + ".png");
    }

    void QueueCapture(ApiRequest r)
    {
        bool clean = r.QFlag("clean");
        _waiting.Add(new Capture(r, CapturePath(r.Q("name") is { Length: > 0 } n ? n : "shot"), clean, clean ? false : null, 0, 0, false, true));
    }

    void QueueViewport(ApiRequest r)
    {
        var j = r.Body;
        _waiting.Add(new Capture(r, CapturePath(j.Str("name", "viewport")), true, j.Flag("showGizmos"), j.Int("width"), j.Int("height"), j.Flag("includeBase64", true), false));
    }

    public void ArmCaptures()
    {
        if (_waiting.Count == 0) return;
        bool? gizmos = _waiting[0].Gizmos;
        for (int i = 0; i < _waiting.Count;)
        {
            if (_waiting[i].Gizmos != gizmos) { i++; continue; }
            _captures.Add(_waiting[i]);
            _waiting.RemoveAt(i);
        }
        if (gizmos is not { } show) return;
        _gizmosBefore = DebugDraw.Enabled;
        DebugDraw.Enabled = show;
        if (!show && _editor != null) _editor.HideOverlayOnce = true;
    }

    public void FlushCaptures()
    {
        if (_captures.Count == 0) return;
        Image? screen = null, view = null;
        try
        {
            foreach (var c in _captures)
            {
                try { c.Request.Ok(Export(c, ref screen, ref view)); }
                catch (Exception ex) { c.Request.Fail(ex); }
            }
        }
        finally
        {
            _captures.Clear();
            if (_gizmosBefore is { } before) DebugDraw.Enabled = before;
            _gizmosBefore = null;
            if (screen is { } s) Raylib.UnloadImage(s);
            if (view is { } v) Raylib.UnloadImage(v);
        }
    }

    object Export(Capture c, ref Image? screen, ref Image? view)
    {
        bool minimized = Raylib.IsWindowMinimized();
        bool useView = (c.Clean || minimized) && _engine.ViewportTarget is not null;
        if (!useView && minimized) throw new InvalidOperationException("La ventana esta minimizada: no se puede capturar la pantalla");
        Image source;
        if (useView && _engine.ViewportTarget is { } rt)
        {
            if (view == null)
            {
                var v = Raylib.LoadImageFromTexture(rt.Texture);
                Raylib.ImageFlipVertical(ref v);
                view = v;
            }
            source = view.Value;
        }
        else
        {
            if (screen == null)
            {
                Rlgl.DrawRenderBatchActive();
                screen = Raylib.LoadImageFromScreen();
            }
            source = screen.Value;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(c.Path)!);
        int width = source.Width, height = source.Height;
        if (c.Width > 0 || c.Height > 0)
        {
            var copy = Raylib.ImageCopy(source);
            try
            {
                Fit(ref copy, c.Width, c.Height);
                width = copy.Width;
                height = copy.Height;
                Save(copy, c.Path);
            }
            finally { Raylib.UnloadImage(copy); }
        }
        else Save(source, c.Path);

        string relative = _engine.Paths.Relative(c.Path);
        if (c.Legacy) return new { path = c.Path, relative, width, height, clean = useView || c.Clean };
        return new
        {
            filePath = c.Path,
            relative,
            width,
            height,
            mimeType = "image/png",
            playState = _engine.PlayState,
            camera = CameraInfo(),
            imageBase64 = c.Base64 ? Convert.ToBase64String(File.ReadAllBytes(c.Path)) : null
        };
    }

    static void Save(Image image, string path)
    {
        if (!Raylib.ExportImage(image, path)) throw new IOException($"No se pudo guardar {path}");
    }

    static void Fit(ref Image image, int width, int height)
    {
        float aspect = image.Width / (float)image.Height;
        if (width <= 0) width = Math.Max(1, (int)MathF.Round(height * aspect));
        if (height <= 0) height = Math.Max(1, (int)MathF.Round(width / aspect));
        float wanted = width / (float)height;
        float w = image.Width, h = image.Height;
        if (wanted > aspect) h = MathF.Max(1, MathF.Round(w / wanted));
        else w = MathF.Max(1, MathF.Round(h * wanted));
        if (w < image.Width || h < image.Height)
            Raylib.ImageCrop(ref image, new Rectangle(MathF.Floor((image.Width - w) / 2), MathF.Floor((image.Height - h) / 2), w, h));
        Raylib.ImageResize(ref image, width, height);
    }

    public void FailCaptures()
    {
        foreach (var c in _captures.Concat(_waiting)) c.Request.Fail(new ApiException(503, "Motor cerrandose"));
        _captures.Clear();
        _waiting.Clear();
    }
}
