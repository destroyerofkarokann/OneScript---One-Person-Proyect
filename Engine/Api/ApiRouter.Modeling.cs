using System.Numerics;
using System.Text.Json;
using OneScript.Anim;
using OneScript.Core;
using OneScript.Gameplay;
using OneScript.Graphics;
using OneScript.Meshes;
using OneScript.Modeling;
using Raylib_cs;

namespace OneScript.Api;

public sealed partial class ApiRouter
{
    static string FormaText(JsonElement j)
    {
        if (!j.Has("forma", out var f)) throw new ArgumentException("Falta 'forma', p. ej. box(2,1,1) | bevel(0.05)");
        if (f.ValueKind == JsonValueKind.String) return f.GetString()!;
        if (f.ValueKind == JsonValueKind.Array && f.EnumerateArray().All(l => l.ValueKind == JsonValueKind.String)) return string.Join("\n", f.EnumerateArray().Select(l => l.GetString()));
        throw JsonUtil.Bad("forma", "un texto Forma-Pipe o una lista de lineas");
    }

    object FormaStats(Forma forma, MeshData data)
    {
        var b = data.Bounds;
        var size = b.Max - b.Min;
        return new
        {
            triangles = data.TriangleCount,
            faces = forma.Faces,
            closed = forma.IsClosed,
            volume = Math.Round(forma.Volume, 5),
            width = MathF.Round(size.X, 4),
            height = MathF.Round(size.Y, 4),
            depth = MathF.Round(size.Z, 4),
            min = JsonUtil.Arr(b.Min),
            max = JsonUtil.Arr(b.Max),
            notes = forma.Notes
        };
    }

    string RenderPreview(JsonElement j, string name, MeshData data, Shading shading, float outline, Color outlineColor)
    {
        string png = Path.Combine(_engine.Paths.Previews, name + ".png");
        QuadViewRenderer.Render(data, _engine.Shaders, png, shading, outline, outlineColor, j.Flag("wireframe"));
        return png;
    }

    static string? Base64(JsonElement j, string? png, bool def) =>
        png != null && j.Flag("includeBase64", def) ? Convert.ToBase64String(File.ReadAllBytes(png)) : null;

    object FormaBuild(JsonElement j)
    {
        string text = FormaText(j), name = ProjectPaths.SafeName(j.Str("name", "forma"));
        bool save = j.Flag("save", true), spawn = j.Flag("spawn", !save);
        if (!save && !spawn) throw new ArgumentException("Con save:false hace falta spawn:true, o la pieza no quedaria en ningun lado");
        var shading = j.Has("shading") ? MeshRenderer.ParseShading(j.Str("shading")) : Shading.Cel;
        float outline = Outline(j, 0.012f);
        var outlineColor = j.Col("outlineColor", Color.Black);
        var forma = Forma.Parse(text);
        var data = forma.Build();

        string source = FormaParser.Prefix + text;
        string? glb = null, recipe = null;
        if (save)
        {
            source = $"Models/{name}.glb";
            glb = _engine.Paths.Resolve(source, ".glb");
            GltfExporter.Export(data, glb, name);
            recipe = _engine.Paths.Resolve($"Models/{name}.forma", ".forma");
            SceneManager.WriteAtomic(recipe, text);
            _engine.Assets.Reload(source);
        }
        string? png = j.Flag("preview", true) ? RenderPreview(j, name, data, shading, outline, outlineColor) : null;
        var entity = spawn ? SpawnModel(j, name, source, shading, outline, outlineColor) : null;
        Log.Info($"Forma '{name}': {data.TriangleCount} triangulos");
        return new
        {
            name,
            source,
            glb,
            recipe = recipe != null ? _engine.Paths.Relative(recipe) : null,
            filePath = png,
            stats = FormaStats(forma, data),
            entity,
            imageBase64 = Base64(j, png, false)
        };
    }

    object FormaPreview(JsonElement j)
    {
        string name = ProjectPaths.SafeName(j.Str("name", "forma_preview"));
        var shading = j.Has("shading") ? MeshRenderer.ParseShading(j.Str("shading")) : Shading.Cel;
        var forma = Forma.Parse(FormaText(j));
        var data = forma.Build();
        string png = RenderPreview(j, name, data, shading, Outline(j, 0.012f), j.Col("outlineColor", Color.Black));
        return new { filePath = png, relative = _engine.Paths.Relative(png), stats = FormaStats(forma, data), imageBase64 = Base64(j, png, true) };
    }

    object SpawnModel(JsonElement j, string name, string source, Shading shading, float outline, Color outlineColor)
    {
        string entityName = j.Str("entity", name);
        var e = Scene.Find(entityName);
        if (e == null)
        {
            e = Scene.Create(entityName);
            try
            {
                e.AddComponent(new MeshRenderer { Source = source, Shading = shading, Outline = outline, OutlineColor = outlineColor });
            }
            catch
            {
                Scene.Destroy(e);
                throw;
            }
        }
        else if (e.GetComponent<MeshRenderer>() is { } existing)
        {
            existing.SetSource(source);
            existing.Shading = shading;
            existing.Outline = outline;
            existing.OutlineColor = outlineColor;
        }
        else
        {
            e.AddComponent(new MeshRenderer { Source = source, Shading = shading, Outline = outline, OutlineColor = outlineColor });
        }
        e.Position = j.Vec3("position", e.Position);
        e.Rotation = j.Rot("rotation", e.Rotation);
        e.Scale = j.Scale3("scale", e.Scale);
        return Info(e);
    }

    static UniversalRig18 RequireRig18(Entity e) =>
        e.GetComponent<UniversalRig18>() ?? throw new InvalidOperationException($"'{e.Name}' no tiene Rig18 (crealo con POST /rig/create)");

    static object RigInfo(Entity e)
    {
        var rig = RequireRig18(e);
        var animator = e.GetComponent<AnimatorRig18>();
        return new
        {
            entity = e.Name,
            preset = rig.Spec.Preset.ToString().ToLowerInvariant(),
            height = rig.Spec.Height,
            triangles = rig.Shape.Indices.Length / 3,
            bones = Rig18.Bones,
            endEffector = Rig18.EndFootR,
            clips = Enum.GetNames<RigClip>(),
            current = animator?.Current,
            clip = animator?.Clip,
            speed = animator?.MeasuredSpeed
        };
    }

    object RigCreate(JsonElement j)
    {
        var e = EnsureEntity(j, "entity", "", out bool created);
        try
        {
            Scene.AddOrUpdateComponent(e, "Rig18", j);
            Scene.AddOrUpdateComponent(e, "AnimatorRig18", j.Has("animator", out var a) ? a : default);
            var rig = RequireRig18(e);
            rig.EnsureBuilt();
            if (j.Flag("controller"))
            {
                float h = rig.Spec.Height, r = MathF.Max(0.12f, h * 0.17f);
                Scene.AddOrUpdateComponent(e, "Collider", JsonDocument.Parse(FormattableString.Invariant($"{{\"shape\":\"capsule\",\"radius\":{r},\"height\":{h},\"center\":[0,{h / 2},0]}}")).RootElement);
                if (e.GetComponent<CharacterMotor>() == null) e.AddComponent(new CharacterMotor());
            }
        }
        catch
        {
            if (created) Scene.Destroy(e);
            throw;
        }
        return RigInfo(e);
    }

    object RigPlay(JsonElement j)
    {
        var e = Scene.Require(j.Str("entity"));
        RequireRig18(e);
        var animator = e.GetComponent<AnimatorRig18>() ?? e.AddComponent(new AnimatorRig18());
        float? fade = j.Has("fade") ? j.Num("fade") : null;
        bool? loop = j.Has("loop") ? j.Flag("loop") : null;
        if (!j.Has("clip", out var clip)) throw new ArgumentException("Falta 'clip' (auto, idle, walk, run, jump, attack, un clip guardado o un objeto con tracks)");
        if (clip.ValueKind == JsonValueKind.Object) animator.Play(_engine.Anims.Register(clip, "inline"), loop, fade, j.Num("speed", 1f));
        else animator.Play(j.Str("clip"), fade, j.Num("speed", 1f), loop);
        return new { entity = e.Name, current = animator.Current, baseClip = animator.Clip, action = animator.Busy };
    }

    object RigAttach(JsonElement j)
    {
        var owner = Scene.Require(j.Str("entity"));
        var rig = RequireRig18(owner);
        string bone = j.Str("bone");
        rig.Bone(bone);
        return AttachItem(j, bone, (item, position, rotation) => rig.Attach(item, bone, position, rotation));
    }

    object AttachItem(JsonElement j, string slot, Func<Entity, Vector3?, Quaternion?, Entity> attach)
    {
        Entity item;
        if (j.Has("item")) item = Scene.Require(j.Str("item"));
        else if (j.Has("model"))
        {
            string model = j.Str("model"), fallback = model.StartsWith(FormaParser.Prefix, StringComparison.OrdinalIgnoreCase) ? "forma" : Path.GetFileNameWithoutExtension(model);
            item = Scene.Create(j.Str("name", fallback));
            try
            {
                var r = new MeshRenderer { Source = MeshRenderer.Normalize(model) };
                r.ReadLook(j);
                r.Color = j.Col("color", r.Color);
                item.AddComponent(r);
            }
            catch
            {
                Scene.Destroy(item);
                throw;
            }
        }
        else throw new ArgumentException("Indica 'item' (entidad existente) o 'model' (ruta .glb, primitiva o forma:...)");
        attach(item, j.Has("position") ? j.Vec3("position", Vector3.Zero) : null, j.Has("rotation") ? j.Rot("rotation", Quaternion.Identity) : null);
        if (j.Has("scale")) item.Scale = j.Scale3("scale", item.Scale);
        return new { attached = item.Name, socket = slot, parent = item.Parent?.Name, position = JsonUtil.Arr(item.Position) };
    }

    object RigExport(JsonElement j)
    {
        var spec = j.Has("entity") ? RequireRig18(Scene.Require(j.Str("entity"))).Spec : RigSpec.For(RigPreset.Anime);
        spec = UniversalRig18.ReadSpec(j, spec);
        string name = ProjectPaths.SafeName(j.Str("name", j.Has("entity") ? j.Str("entity") : $"rig18_{spec.Preset.ToString().ToLowerInvariant()}"));
        var body = RigBody.Get(spec);
        string relative = $"Models/{name}.glb", glb = _engine.Paths.Resolve(relative, ".glb");
        body.Export(glb, name);
        _engine.Assets.Reload(relative);
        string? png = j.Flag("preview", true) ? RenderPreview(j, name, body.ToMeshData(), Shading.Cel, Outline(j, 0.012f), Color.Black) : null;
        Log.Info($"Rig18 exportado: {relative}");
        return new
        {
            glb, source = relative, joints = Rig18.BoneCount, vertices = body.Positions.Length, triangles = body.Indices.Length / 3,
            animations = Enum.GetNames<RigClip>(), filePath = png, imageBase64 = Base64(j, png, false)
        };
    }

    object? Rig18Anim(string action, JsonElement j)
    {
        if (action is not ("play" or "stop" or "attach" or "get") || Scene.Find(j.Str("entity")) is not { } e || e.GetComponent<UniversalRig18>() is not { } rig) return null;
        var animator = e.GetComponent<AnimatorRig18>();
        switch (action)
        {
            case "play": return RigPlay(j);
            case "attach":
            {
                string socket = j.Str("socket", j.Str("bone"));
                if (socket.Length == 0) throw new ArgumentException("Falta 'socket'");
                rig.Bone(socket);
                return AttachItem(j, socket, (item, position, rotation) => rig.Attach(item, socket, position, rotation));
            }
            case "stop":
                animator?.Stop(j.Num("fade", 0.12f));
                return new { entity = e.Name, stopped = true };
            default:
                return new { entity = e.Name, hasRig = true, rig = "Rig18", current = animator?.Current, time = animator?.Time, weight = animator?.Weight, speed = animator?.MeasuredSpeed };
        }
    }
}
