using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using OneScript.Modeling;

namespace OneScript.Anim;

public enum Ease { Linear, EaseIn, EaseOut, Cubic }

public enum AnimEventType { HitStop, CameraShake, Particles, Sound, Event }

public struct Keyframe
{
    public float Time;
    public Quaternion Rotation;
    public Vector3 Position;
    public Ease Ease;
}

public sealed class AnimTrack
{
    public required int Bone { get; init; }
    public required Keyframe[] Keys { get; init; }
    public bool HasPosition { get; init; }
}

public sealed class AnimEvent
{
    public float Time;
    public AnimEventType Type;
    public float Duration;
    public float Intensity;
    public string Name = "";
    public string Path = "";
    public bool Global = true;
    public JsonElement? Payload;
}

public sealed class AnimClip
{
    public string Name { get; private set; } = "clip";
    public float Duration { get; private set; }
    public bool Loop { get; private set; }
    public float Speed { get; private set; } = 1f;
    public AnimTrack?[] Tracks { get; } = new AnimTrack?[RigLayout.BoneCount];
    public AnimTrack?[] Tracks18 { get; } = new AnimTrack?[Rig18.BoneCount];
    public AnimEvent[] Events { get; private set; } = Array.Empty<AnimEvent>();

    static Exception UnknownBone(string name) =>
        new ArgumentException($"Hueso desconocido '{name}' (Rig18: {string.Join(", ", Rig18.Bones)}; Rig: {string.Join(", ", RigLayout.Bones)})");

    void SetTrack(string name, Keyframe[] keys, bool hasPosition)
    {
        int bone = RigLayout.IndexOf(name), bone18 = Rig18.IndexOf(name);
        if (bone >= 0) Tracks[bone] = new AnimTrack { Bone = bone, Keys = keys, HasPosition = hasPosition };
        if (bone18 >= 0) Tracks18[bone18] = new AnimTrack { Bone = bone18, Keys = keys, HasPosition = hasPosition };
    }

    public static AnimClip Parse(JsonElement j, string fallbackName = "clip")
    {
        if (j.ValueKind != JsonValueKind.Object) throw new ArgumentException("El clip debe ser un objeto JSON");
        var clip = new AnimClip
        {
            Name = j.Str("name", fallbackName),
            Loop = j.Flag("loop"),
            Speed = Math.Clamp(j.Num("speed", 1f), 0.01f, 20f)
        };
        var events = new List<AnimEvent>();
        float end = 0;

        if (j.Has("tracks", out var tracks))
        {
            if (tracks.ValueKind != JsonValueKind.Object) throw JsonUtil.Bad("tracks", "un objeto { hueso: [keyframes] }");
            foreach (var t in tracks.EnumerateObject())
            {
                if (RigLayout.IndexOf(t.Name) < 0 && Rig18.IndexOf(t.Name) < 0) throw UnknownBone(t.Name);
                if (t.Value.ValueKind != JsonValueKind.Array || t.Value.GetArrayLength() == 0)
                    throw new ArgumentException($"La pista '{t.Name}' necesita al menos 1 keyframe");
                bool hasPos = false;
                var keys = t.Value.EnumerateArray().Select(k =>
                {
                    hasPos |= k.Has("pos") || k.Has("position");
                    return new Keyframe
                    {
                        Time = MathF.Max(0, k.Has("t") ? k.Num("t") : k.Num("time")),
                        Rotation = MathUtil.FromEuler(k.Has("rot") ? k.Vec3("rot", Vector3.Zero) : k.Vec3("rotation", Vector3.Zero)),
                        Position = k.Has("pos") ? k.Vec3("pos", Vector3.Zero) : k.Vec3("position", Vector3.Zero),
                        Ease = ParseEase(k.Str("ease", "linear"))
                    };
                }).OrderBy(k => k.Time).ToArray();
                clip.SetTrack(t.Name, keys, hasPos);
                end = MathF.Max(end, keys[^1].Time);
            }
        }
        else if (j.Has("steps", out var steps))
        {
            end = ParseSteps(clip, steps, events);
        }
        else
        {
            throw new ArgumentException("El clip necesita 'tracks' (keyframes por hueso) o 'steps' (poses en secuencia)");
        }

        if (j.Has("events", out var evs))
            foreach (var e in evs.EnumerateArray())
            {
                var ev = ParseEvent(e);
                events.Add(ev);
                end = MathF.Max(end, ev.Time);
            }

        clip.Events = events.OrderBy(e => e.Time).ToArray();
        clip.Duration = MathF.Max(j.Has("duration") ? j.Num("duration") : end, 0.001f);
        return clip;
    }

    static float ParseSteps(AnimClip clip, JsonElement steps, List<AnimEvent> events)
    {
        if (steps.ValueKind != JsonValueKind.Array || steps.GetArrayLength() is 0 or > 64)
            throw new ArgumentException("'steps' debe tener entre 1 y 64 poses");
        var items = steps.EnumerateArray().ToArray();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in items)
            if (s.Has("pose", out var pose))
                foreach (var p in pose.EnumerateObject())
                {
                    if (RigLayout.IndexOf(p.Name) < 0 && Rig18.IndexOf(p.Name) < 0) throw UnknownBone(p.Name);
                    used.Add(p.Name);
                }

        var keys = used.ToDictionary(b => b, _ => new List<Keyframe> { new() { Time = 0, Rotation = Quaternion.Identity } }, StringComparer.OrdinalIgnoreCase);
        float t = 0;
        foreach (var s in items)
        {
            float duration = Math.Clamp(s.Num("duration", 0.1f), 0.01f, 10f);
            float hold = Math.Clamp(s.Num("hold", 0f), 0f, 10f);
            var ease = ParseEase(s.Str("ease", "cubic"));
            var targets = new Dictionary<string, Quaternion>(StringComparer.OrdinalIgnoreCase);
            if (s.Has("pose", out var pose))
                foreach (var p in pose.EnumerateObject())
                    targets[p.Name] = MathUtil.FromEuler(p.Value.ToVec3(p.Name));
            t += duration;
            foreach (var b in used)
                keys[b].Add(new Keyframe { Time = t, Rotation = targets.GetValueOrDefault(b, Quaternion.Identity), Ease = ease });

            float hitStop = Math.Clamp(s.Num("hitstop", s.Num("hitStop", 0f)), 0f, 1f);
            if (hitStop > 0) events.Add(new AnimEvent { Time = t, Type = AnimEventType.HitStop, Duration = hitStop });
            if (s.Has("shake", out var shake))
                events.Add(new AnimEvent { Time = t, Type = AnimEventType.CameraShake, Intensity = shake.Num("intensity", 0.3f), Duration = shake.Num("duration", 0.2f) });
            if (s.Flag("hit")) events.Add(new AnimEvent { Time = t, Type = AnimEventType.Event, Name = "hit" });

            if (hold > 0)
            {
                t += hold;
                foreach (var b in used)
                    keys[b].Add(new Keyframe { Time = t, Rotation = keys[b][^1].Rotation, Ease = Ease.Linear });
            }
        }
        foreach (var (b, list) in keys)
            clip.SetTrack(b, list.ToArray(), false);
        return t;
    }

    static AnimEvent ParseEvent(JsonElement e)
    {
        string type = e.Str("type").ToLowerInvariant();
        var ev = new AnimEvent
        {
            Time = MathF.Max(0, e.Has("t") ? e.Num("t") : e.Num("time")),
            Type = type switch
            {
                "hitstop" => AnimEventType.HitStop,
                "camerashake" or "shake" => AnimEventType.CameraShake,
                "particles" or "particle" => AnimEventType.Particles,
                "sound" or "audio" => AnimEventType.Sound,
                "event" or "emit" => AnimEventType.Event,
                _ => throw new ArgumentException($"Tipo de evento desconocido '{type}' (hitStop, cameraShake, particles, sound, event)")
            },
            Name = e.Str("name"),
            Path = e.Str("path"),
            Global = e.Str("scope", "global") != "self",
            Payload = e.Has("payload", out var p) ? p.Clone() : null
        };
        ev.Duration = Math.Clamp(e.Num("duration", ev.Type == AnimEventType.HitStop ? 0.08f : 0.25f), 0f, 5f);
        ev.Intensity = e.Num("intensity", 0.3f);
        if (ev.Type == AnimEventType.Event && ev.Name.Length == 0) throw new ArgumentException("Un evento 'event' necesita 'name'");
        return ev;
    }

    public static Ease ParseEase(string s) => s.ToLowerInvariant() switch
    {
        "linear" or "" => Ease.Linear,
        "easein" or "ease_in" or "in" => Ease.EaseIn,
        "easeout" or "ease_out" or "out" => Ease.EaseOut,
        "cubic" or "easeinout" or "ease_in_out" or "smooth" => Ease.Cubic,
        _ => throw new ArgumentException($"ease desconocido '{s}' (linear, easeIn, easeOut, cubic)")
    };

    public static float Apply(Ease e, float u)
    {
        u = Math.Clamp(u, 0f, 1f);
        return e switch
        {
            Ease.EaseIn => u * u,
            Ease.EaseOut => 1f - (1f - u) * (1f - u),
            Ease.Cubic => u < 0.5f ? 4f * u * u * u : 1f - MathF.Pow(-2f * u + 2f, 3f) / 2f,
            _ => u
        };
    }

    public static void Sample(AnimTrack track, float time, out Quaternion rotation, out Vector3 position)
    {
        var keys = track.Keys;
        if (keys.Length == 1 || time <= keys[0].Time)
        {
            rotation = keys[0].Rotation;
            position = keys[0].Position;
            return;
        }
        if (time >= keys[^1].Time)
        {
            rotation = keys[^1].Rotation;
            position = keys[^1].Position;
            return;
        }
        int i = 0;
        while (i + 1 < keys.Length && keys[i + 1].Time < time) i++;
        ref readonly var a = ref keys[i];
        ref readonly var b = ref keys[i + 1];
        float span = b.Time - a.Time;
        float u = span > 1e-6f ? Apply(b.Ease, (time - a.Time) / span) : 1f;
        rotation = Quaternion.Slerp(a.Rotation, b.Rotation, u);
        position = Vector3.Lerp(a.Position, b.Position, u);
    }
}
