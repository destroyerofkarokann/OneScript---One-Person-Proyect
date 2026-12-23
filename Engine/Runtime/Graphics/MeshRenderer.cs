using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Graphics;

public sealed class MeshRenderer : Component
{
    public override string TypeName => "MeshRenderer";

    public string Source = "prim:cube";
    public Color Color = Color.White;
    public bool Visible = true;
    public Shading Shading = Shading.Lit;
    public float Outline;
    public Color OutlineColor = Color.Black;
    public float WaveAmplitude = 0.15f;
    public float WaveFrequency = 0.8f;
    public float WaveSpeed = 1.2f;
    public float ScrollSpeed = 0.05f;
    public ModelAsset? Asset { get; private set; }

    public bool IsTransparent => Color.A < 255 || Shading == Shading.Water;

    public Vector4 WaveParams => new(WaveAmplitude, WaveFrequency, WaveSpeed, ScrollSpeed);

    public static string Normalize(string source)
    {
        string s = source.Trim();
        return Array.IndexOf(AssetCache.Primitives, s.ToLowerInvariant()) >= 0 ? AssetCache.PrimitivePrefix + s.ToLowerInvariant() : s;
    }

    public static Shading ParseShading(string text) =>
        Enum.TryParse<Shading>(text, true, out var s) ? s : throw JsonUtil.Bad("shading", "lit, cel, unlit o water");

    public void SetSource(string source)
    {
        source = Normalize(source);
        if (Entity == null)
        {
            Source = source;
            return;
        }
        var cache = Entity.Scene.Assets;
        if (Asset != null && string.Equals(cache.KeyFor(source), Asset.Key, StringComparison.OrdinalIgnoreCase)) return;
        var next = cache.AcquireModel(source);
        cache.Release(Asset);
        Asset = next;
        Source = source;
    }

    protected internal override void OnAttach() => Asset = Entity.Scene.Assets.AcquireModel(Source);

    protected internal override void OnDetach()
    {
        Entity.Scene.Assets.Release(Asset);
        Asset = null;
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("source", Source);
        w.WriteColor("color", Color);
        w.WriteBoolean("visible", Visible);
        w.WriteString("shading", Shading.ToString().ToLowerInvariant());
        w.WriteNumber("outline", Outline);
        w.WriteColor("outlineColor", OutlineColor);
        if (Shading == Shading.Water)
        {
            w.WriteStartObject("water");
            w.WriteNumber("amplitude", WaveAmplitude);
            w.WriteNumber("frequency", WaveFrequency);
            w.WriteNumber("speed", WaveSpeed);
            w.WriteNumber("scroll", ScrollSpeed);
            w.WriteEndObject();
        }
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        string? src = d.Has("source") ? d.Str("source") : d.Has("primitive") ? "prim:" + d.Str("primitive") : d.Has("model") ? d.Str("model") : null;
        if (src != null) SetSource(src);
        Color = d.Col("color", Color);
        Visible = d.Flag("visible", Visible);
        Enabled = d.Flag("enabled", Enabled);
        ReadLook(d);
    }

    public void ReadLook(JsonElement d)
    {
        if (d.Has("shading")) Shading = ParseShading(d.Str("shading"));
        if (d.Has("outline", out var o))
            Outline = o.ValueKind switch
            {
                JsonValueKind.True => 0.03f,
                JsonValueKind.False => 0f,
                _ => Math.Clamp(d.Num("outline"), 0f, 1f)
            };
        OutlineColor = d.Col("outlineColor", OutlineColor);
        if (d.Has("water", out var w))
        {
            Shading = Shading.Water;
            WaveAmplitude = w.Num("amplitude", WaveAmplitude);
            WaveFrequency = w.Num("frequency", WaveFrequency);
            WaveSpeed = w.Num("speed", WaveSpeed);
            ScrollSpeed = w.Num("scroll", ScrollSpeed);
        }
    }
}
