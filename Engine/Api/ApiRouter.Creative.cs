using System.Numerics;
using System.Text.Json;
using OneScript.Audio;
using OneScript.Core;
using OneScript.Graphics;
using OneScript.Procedural;
using Raylib_cs;

namespace OneScript.Api;

public sealed partial class ApiRouter
{
    static readonly (string From, string To)[] SkyAliases =
        { ("zenith", "skyTop"), ("horizon", "skyHorizon"), ("ground", "skyGround"), ("glow", "sunGlow") };

    object SkySet(JsonElement j)
    {
        var data = ToJson(w =>
        {
            foreach (var p in j.EnumerateObject())
            {
                int alias = Array.FindIndex(SkyAliases, a => a.From == p.Name);
                w.WritePropertyName(alias >= 0 ? SkyAliases[alias].To : p.Name);
                p.Value.WriteTo(w);
            }
        });
        _engine.Environment.Read(data);
        return new { preset = j.Has("preset") ? j.Str("preset").ToLowerInvariant() : null, environment = ToJson(_engine.Environment.Write) };
    }

    object ParticleSpawn(JsonElement j)
    {
        var ps = _engine.Particles;
        var preset = ps.Require(j.Str("preset", "spark")).Clone();
        preset.Read(j);
        Entity? follow = j.Has("entity") ? Scene.Require(j.Str("entity")) : null;
        if (follow == null && !j.Has("position")) throw new ArgumentException("Falta 'position' o 'entity'");
        Scene.UpdateTransforms();
        var origin = follow != null ? j.Vec3("offset", Vector3.Zero) : j.Vec3("position", Vector3.Zero) + j.Vec3("offset", Vector3.Zero);
        var world = follow != null ? Vector3.Transform(origin, follow.WorldMatrix) : origin;
        Vector3? direction = j.Has("direction") ? j.Vec3("direction", Vector3.UnitY) : null;
        float scale = j.Num("scale", 1f), duration = j.Num("duration");
        int emitted = 0;
        if (duration > 0) ps.Play(preset, origin, follow, direction, scale, preset.Rate, duration);
        else emitted = ps.Emit(preset, world, direction, scale, preset.Count);
        return new { preset = preset.Name, emitted, duration, rate = duration > 0 ? preset.Rate : 0, streams = ps.StreamCount, alive = ps.Count, position = JsonUtil.Arr(world) };
    }

    object TextureGenerate(JsonElement j)
    {
        float normal = j.Has("normalMap", out var nm)
            ? nm.ValueKind switch { JsonValueKind.True => 2f, JsonValueKind.False => 0f, _ => j.Num("normalMap") }
            : 0f;
        var spec = new TextureSpec(j.Str("preset").ToLowerInvariant())
        {
            Size = j.Int("size", 256),
            Seed = j.Int("seed", 1),
            Scale = j.Int("scale", 1),
            ColorA = j.Has("colorA") ? j.Col("colorA", Color.White) : null,
            ColorB = j.Has("colorB") ? j.Col("colorB", Color.White) : null
        }.Validated();
        var normalSpec = normal > 0 ? (spec with { Normal = normal, ColorA = null, ColorB = null }).Validated() : null;
        var target = j.Has("entity") ? Scene.Require(j.Str("entity")) : null;
        var renderer = target == null ? null : target.GetComponent<MeshRenderer>() ?? throw new InvalidOperationException($"'{target.Name}' no tiene MeshRenderer");

        string texture = spec.ToString();
        string? normalMap = normalSpec?.ToString();
        string? file = null, normalFile = null;
        if (j.Flag("save", true))
        {
            string name = ProjectPaths.SafeName(j.Str("name", $"{spec.Preset}_{spec.Seed}"));
            var map = TextureGen.Generate(spec);
            texture = SaveTexture(name, map.Pixels, map.Size, out file);
            if (normalSpec != null) normalMap = SaveTexture(name + "_n", TextureGen.NormalMap(map.Heights, map.Size, map.Size, normal), map.Size, out normalFile);
        }
        if (renderer != null)
        {
            renderer.SetTexture(texture);
            if (normalMap != null) renderer.SetNormalMap(normalMap);
            if (j.Has("tiling", out var tiling)) renderer.Tiling = tiling.ValueKind == JsonValueKind.Number ? new Vector2(tiling.GetSingle()) : j.Vec2("tiling", renderer.Tiling);
        }
        return new { texture, normalMap, filePath = file, normalFilePath = normalFile, size = spec.Size, seed = spec.Seed, tileable = true, entity = target?.Name };
    }

    string SaveTexture(string name, Color[] pixels, int size, out string full)
    {
        string relative = $"Textures/{name}.png";
        full = _engine.Paths.Resolve(relative, ".png");
        TextureGen.SavePng(pixels, size, size, full);
        _engine.Assets.ReloadTexture(relative);
        return relative;
    }

    object SynthAudio(JsonElement j)
    {
        SynthSpec spec;
        string preset = j.Str("preset").ToLowerInvariant();
        if (preset.Length > 0)
        {
            if (j.Has("wave")) throw new ArgumentException("Usa 'preset' o 'wave', no ambos");
            spec = SynthSpec.Parse(SynthSpec.Prefix + preset) with { Seed = j.Int("seed"), Volume = j.Num("volume", 1f) };
        }
        else
        {
            var wave = Enum.Parse<Waveform>(j.Str("wave", "Sine"), true);
            var d = new SynthLayer(wave);
            spec = new SynthSpec(wave.ToString().ToLowerInvariant())
            {
                Seed = j.Int("seed"),
                Volume = j.Num("volume", 1f),
                Custom = d with
                {
                    Frequency = j.Num("frequency", d.Frequency),
                    FrequencySlide = j.Num("frequencySlide", d.FrequencySlide),
                    Attack = j.Num("attack", d.Attack),
                    Decay = j.Num("decay", d.Decay),
                    Sustain = j.Num("sustain", d.Sustain),
                    Hold = j.Num("hold", d.Hold),
                    Release = j.Num("release", d.Release),
                    LowPass = j.Num("lowPass", d.LowPass)
                }
            };
        }

        var pcm = AudioSynth.Render(spec);
        string clip = spec.ToString();
        string? file = null;
        if (j.Flag("save", j.Has("name")))
        {
            string name = ProjectPaths.SafeName(j.Str("name", spec.Name));
            clip = $"Audio/{name}.wav";
            file = _engine.Paths.Resolve(clip, ".wav");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, AudioSynth.ToWav(pcm));
            _engine.Audio.Reload(clip);
        }
        int voice = -1;
        if (j.Flag("play", true))
            voice = _engine.Audio.Play(clip, j.Has("position") ? j.Vec3("position", Vector3.Zero) : null);
        return new
        {
            clip,
            filePath = file,
            sampleRate = AudioSynth.SampleRate,
            bits = 16,
            durationMs = MathF.Round(pcm.Length * 1000f / AudioSynth.SampleRate, 1),
            voice,
            available = _engine.Audio.Available
        };
    }
}