using System.Buffers.Binary;
using System.Text;
using OneScript.Procedural;

namespace OneScript.Audio;

public enum Waveform { Sine, Square, Sawtooth, Triangle, WhiteNoise, PinkNoise }

public sealed record SynthLayer(Waveform Wave)
{
    public float Frequency { get; init; } = 440f;
    public float FrequencySlide { get; init; }
    public float Attack { get; init; } = 0.005f;
    public float Decay { get; init; } = 0.08f;
    public float Sustain { get; init; } = 0.5f;
    public float Hold { get; init; } = 0.05f;
    public float Release { get; init; } = 0.12f;
    public float LowPass { get; init; }
    public float Volume { get; init; } = 0.8f;
    public float Delay { get; init; }

    public float Duration => Attack + Decay + Hold + Release;

    public float Envelope(float t)
    {
        if (t < 0) return 0;
        if (t < Attack) return t / Attack;
        t -= Attack;
        if (t < Decay) return 1f + (Sustain - 1f) * (t / Decay);
        t -= Decay;
        if (t < Hold) return Sustain;
        t -= Hold;
        return t < Release ? Sustain * (1f - t / Release) : 0;
    }
}

public sealed record SynthSpec(string Name)
{
    public const string Prefix = "synth:";

    public int Seed { get; init; }
    public float Volume { get; init; } = 1f;
    public SynthLayer? Custom { get; init; }

    public static bool IsSpec(string text) => text.TrimStart().StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    public static SynthSpec Parse(string text)
    {
        var t = new SpecText(text, Prefix);
        SynthLayer? layer = null;
        if (Array.IndexOf(AudioSynth.Presets, t.Head) < 0)
        {
            if (!Enum.TryParse<Waveform>(t.Head, true, out var wave) || char.IsDigit(t.Head[0]))
                throw new ArgumentException($"Sonido desconocido '{t.Head}' (presets: {string.Join(", ", AudioSynth.Presets)}; ondas: {string.Join(", ", Enum.GetNames<Waveform>())})");
            var d = new SynthLayer(wave);
            layer = d with
            {
                Frequency = t.Num("f", d.Frequency),
                FrequencySlide = t.Num("slide", d.FrequencySlide),
                Attack = t.Num("a", d.Attack),
                Decay = t.Num("d", d.Decay),
                Sustain = t.Num("s", d.Sustain),
                Hold = t.Num("h", d.Hold),
                Release = t.Num("r", d.Release),
                LowPass = t.Num("lp", d.LowPass)
            };
        }
        return new SynthSpec(t.Head) { Seed = t.Int("seed", 0), Volume = t.Num("v", 1f), Custom = layer };
    }

    public override string ToString()
    {
        var sb = new StringBuilder(Prefix).Append(Name.ToLowerInvariant());
        if (Custom is { } c)
        {
            var d = new SynthLayer(c.Wave);
            SpecText.Append(sb, "f", c.Frequency, d.Frequency);
            SpecText.Append(sb, "slide", c.FrequencySlide, d.FrequencySlide);
            SpecText.Append(sb, "a", c.Attack, d.Attack);
            SpecText.Append(sb, "d", c.Decay, d.Decay);
            SpecText.Append(sb, "s", c.Sustain, d.Sustain);
            SpecText.Append(sb, "h", c.Hold, d.Hold);
            SpecText.Append(sb, "r", c.Release, d.Release);
            SpecText.Append(sb, "lp", c.LowPass, d.LowPass);
        }
        SpecText.Append(sb, "seed", Seed, 0);
        SpecText.Append(sb, "v", Volume, 1f);
        return sb.ToString();
    }
}

public static class AudioSynth
{
    public const int SampleRate = 44100;
    public const float MaxDuration = 10f;

    public static readonly string[] Presets = { "jump", "hit", "explosion", "coin", "laser", "footstep", "powerup", "ui_click" };

    static SynthLayer[] Layers(string preset) => preset switch
    {
        "jump" => new[]
        {
            new SynthLayer(Waveform.Square) { Frequency = 260, FrequencySlide = 1500, Attack = 0.004f, Decay = 0.05f, Sustain = 0.6f, Hold = 0.06f, Release = 0.12f, LowPass = 3200, Volume = 0.45f },
            new SynthLayer(Waveform.Sine) { Frequency = 260, FrequencySlide = 1500, Attack = 0.004f, Decay = 0.05f, Sustain = 0.6f, Hold = 0.06f, Release = 0.12f, Volume = 0.4f }
        },
        "hit" => new[]
        {
            new SynthLayer(Waveform.WhiteNoise) { Attack = 0.001f, Decay = 0.05f, Sustain = 0.25f, Hold = 0.01f, Release = 0.08f, LowPass = 4200, Volume = 0.7f },
            new SynthLayer(Waveform.Triangle) { Frequency = 220, FrequencySlide = -1100, Attack = 0.001f, Decay = 0.06f, Sustain = 0.4f, Hold = 0.01f, Release = 0.1f, Volume = 0.8f }
        },
        "explosion" => new[]
        {
            new SynthLayer(Waveform.PinkNoise) { Attack = 0.004f, Decay = 0.25f, Sustain = 0.45f, Hold = 0.15f, Release = 0.85f, LowPass = 1500, Volume = 1f },
            new SynthLayer(Waveform.Sine) { Frequency = 95, FrequencySlide = -60, Attack = 0.002f, Decay = 0.3f, Sustain = 0.4f, Hold = 0.05f, Release = 0.5f, Volume = 0.8f },
            new SynthLayer(Waveform.WhiteNoise) { Attack = 0.001f, Decay = 0.06f, Sustain = 0.1f, Hold = 0f, Release = 0.1f, LowPass = 6000, Volume = 0.5f }
        },
        "coin" => new[]
        {
            new SynthLayer(Waveform.Square) { Frequency = 987.77f, Attack = 0.002f, Decay = 0.02f, Sustain = 0.7f, Hold = 0.04f, Release = 0.02f, LowPass = 7000, Volume = 0.4f },
            new SynthLayer(Waveform.Square) { Frequency = 1318.51f, Attack = 0.002f, Decay = 0.06f, Sustain = 0.6f, Hold = 0.06f, Release = 0.32f, LowPass = 7000, Volume = 0.4f, Delay = 0.075f }
        },
        "laser" => new[]
        {
            new SynthLayer(Waveform.Sawtooth) { Frequency = 1700, FrequencySlide = -6200, Attack = 0.001f, Decay = 0.06f, Sustain = 0.6f, Hold = 0.06f, Release = 0.1f, LowPass = 5200, Volume = 0.5f },
            new SynthLayer(Waveform.Square) { Frequency = 860, FrequencySlide = -3000, Attack = 0.001f, Decay = 0.06f, Sustain = 0.4f, Hold = 0.05f, Release = 0.1f, LowPass = 4000, Volume = 0.25f }
        },
        "footstep" => new[]
        {
            new SynthLayer(Waveform.PinkNoise) { Attack = 0.002f, Decay = 0.035f, Sustain = 0.2f, Hold = 0.005f, Release = 0.06f, LowPass = 900, Volume = 0.9f },
            new SynthLayer(Waveform.Sine) { Frequency = 110, FrequencySlide = -500, Attack = 0.001f, Decay = 0.03f, Sustain = 0.2f, Hold = 0f, Release = 0.04f, Volume = 0.5f }
        },
        "powerup" => new[]
        {
            Note(523.25f, 0f), Note(659.25f, 0.08f), Note(783.99f, 0.16f), Note(1046.5f, 0.24f) with { Hold = 0.12f, Release = 0.35f }
        },
        "ui_click" => new[]
        {
            new SynthLayer(Waveform.Triangle) { Frequency = 1250, FrequencySlide = -5000, Attack = 0.001f, Decay = 0.015f, Sustain = 0.35f, Hold = 0.005f, Release = 0.03f, Volume = 0.7f }
        },
        _ => throw new ArgumentException($"Preset de sonido desconocido '{preset}' (hay: {string.Join(", ", Presets)})")
    };

    static SynthLayer Note(float frequency, float delay) =>
        new(Waveform.Triangle) { Frequency = frequency, Attack = 0.004f, Decay = 0.04f, Sustain = 0.6f, Hold = 0.04f, Release = 0.12f, Volume = 0.6f, Delay = delay };

    public static short[] Render(SynthSpec spec)
    {
        var layers = spec.Custom is { } custom ? new[] { custom } : Layers(spec.Name);
        float tune = spec.Seed == 0 ? 1f : 0.92f + 0.16f * Noise.Unit(Noise.Hash(spec.Seed, 3, 7, 11));
        float seconds = layers.Max(l => l.Delay + l.Duration);
        if (!(seconds > 0.001f)) throw new ArgumentException("El sonido no tiene duracion (attack + decay + hold + release)");
        if (seconds > MaxDuration) throw new ArgumentException($"El sonido no puede durar mas de {MaxDuration:0} s");

        var mix = new float[(int)(seconds * SampleRate) + 1];
        for (int i = 0; i < layers.Length; i++) Add(mix, layers[i], tune, unchecked(spec.Seed * 31 + i));

        float peak = 0;
        foreach (float s in mix) peak = MathF.Max(peak, MathF.Abs(s));
        float gain = Math.Clamp(spec.Volume, 0f, 1f) * 0.95f * (peak > 1f ? 1f / peak : 1f);
        var pcm = new short[mix.Length];
        for (int i = 0; i < mix.Length; i++) pcm[i] = (short)MathF.Round(Math.Clamp(mix[i] * gain, -1f, 1f) * 32767f);
        return pcm;
    }

    static void Add(float[] mix, SynthLayer l, float tune, int seed)
    {
        const float Dt = 1f / SampleRate;
        int start = (int)(l.Delay * SampleRate), count = Math.Min((int)(l.Duration * SampleRate), mix.Length - start);
        float smoothing = l.LowPass > 0 ? 1f - MathF.Exp(-MathF.Tau * MathF.Min(l.LowPass, SampleRate * 0.45f) * Dt) : 1f;
        float low = 0, b0 = 0, b1 = 0, b2 = 0;
        double phase = 0;
        for (int i = 0; i < count; i++)
        {
            float t = i * Dt;
            float value;
            if (l.Wave is Waveform.WhiteNoise or Waveform.PinkNoise)
            {
                float white = Noise.Unit(Noise.Hash(i, 41, 5, seed)) * 2f - 1f;
                if (l.Wave == Waveform.PinkNoise)
                {
                    b0 = 0.99765f * b0 + white * 0.0990460f;
                    b1 = 0.96300f * b1 + white * 0.2965164f;
                    b2 = 0.57000f * b2 + white * 1.0526913f;
                    white = (b0 + b1 + b2 + white * 0.1848f) * 0.25f;
                }
                value = white;
            }
            else
            {
                float p = (float)phase;
                value = l.Wave switch
                {
                    Waveform.Sine => MathF.Sin(MathF.Tau * p),
                    Waveform.Square => p < 0.5f ? 1f : -1f,
                    Waveform.Sawtooth => 2f * p - 1f,
                    _ => 1f - 4f * MathF.Abs(p - 0.5f)
                };
                double frequency = Math.Clamp((l.Frequency + l.FrequencySlide * t) * tune, 20f, SampleRate * 0.45f);
                phase += frequency * Dt;
                phase -= Math.Floor(phase);
            }
            low += (value - low) * smoothing;
            mix[start + i] += low * l.Envelope(t) * l.Volume;
        }
    }

    public static byte[] ToWav(short[] pcm)
    {
        int bytes = pcm.Length * 2;
        var wav = new byte[44 + bytes];
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), 36 + bytes);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), SampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), bytes);
        for (int i = 0; i < pcm.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + i * 2), pcm[i]);
        return wav;
    }

    public static byte[] Wav(SynthSpec spec) => ToWav(Render(spec));
}
