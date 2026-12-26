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
    public Color? DeepColor;
    public Color FoamColor = new(240, 250, 255, 255);
    public float Foam = 0.9f;
    public float FoamWidth = 0.6f;
    public float DepthFade = 2.5f;
    public Color RimColor = Color.White;
    public float RimIntensity = 0.25f;
    public float RimPower = 3.5f;
    public Color? ShadowTint;
    public bool CastShadows = true;
    public bool ReceiveShadows = true;
    public string Texture = "";
    public string NormalMap = "";
    public float NormalStrength = 1f;
    public Vector2 Tiling = Vector2.One;
    public ModelAsset? Asset { get; private set; }
    internal IMeshDeformer? Deformer;
    public TextureAsset? TextureAsset { get; private set; }
    public TextureAsset? NormalAsset { get; private set; }

    public bool IsTransparent => Color.A < 255 || Shading == Shading.Water;

    public Vector4 WaveParams => new(WaveAmplitude, WaveFrequency, WaveSpeed, ScrollSpeed);

    public Surface Surface => new(
        new Vector4(EnvironmentSystem.Rgb(RimColor), RimIntensity), RimPower,
        ShadowTint is { } s ? new Vector4(EnvironmentSystem.Rgb(s), 1f) : Vector4.Zero,
        ReceiveShadows ? 1f : 0f, Tiling, NormalAsset != null ? NormalStrength : 0f);

    public WaterLook WaterLook
    {
        get
        {
            var deep = DeepColor is { } c ? EnvironmentSystem.Rgb(c) : EnvironmentSystem.Rgb(Color) * 0.42f;
            return new WaterLook(WaveParams, new Vector4(deep, DepthFade), new Vector4(EnvironmentSystem.Rgb(FoamColor), Foam), FoamWidth);
        }
    }

    public void SetTexture(string path)
    {
        if (Entity != null)
        {
            var next = path.Length > 0 ? Entity.Scene.Assets.AcquireTexture(path) : null;
            Entity.Scene.Assets.Release(TextureAsset);
            TextureAsset = next;
        }
        Texture = path;
    }

    public void SetNormalMap(string path)
    {
        if (Entity != null)
        {
            var next = path.Length > 0 ? Entity.Scene.Assets.AcquireTexture(path) : null;
            Entity.Scene.Assets.Release(NormalAsset);
            NormalAsset = next;
        }
        NormalMap = path;
    }

    TextureAsset? TryTexture(string path)
    {
        if (path.Length == 0) return null;
        try { return Entity.Scene.Assets.AcquireTexture(path); }
        catch (Exception ex)
        {
            Log.Warn($"{Entity.Name}: textura {path} no cargada ({ex.Message})");
            return null;
        }
    }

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

    protected internal override void OnAttach()
    {
        Asset = Entity.Scene.Assets.AcquireModel(Source);
        TextureAsset = TryTexture(Texture);
        NormalAsset = TryTexture(NormalMap);
    }

    protected internal override void OnDetach()
    {
        Entity.Scene.Assets.Release(Asset);
        Entity.Scene.Assets.Release(TextureAsset);
        Entity.Scene.Assets.Release(NormalAsset);
        Asset = null;
        TextureAsset = NormalAsset = null;
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("source", Source);
        w.WriteColor("color", Color);
        w.WriteBoolean("visible", Visible);
        w.WriteString("shading", Shading.ToString().ToLowerInvariant());
        w.WriteNumber("outline", Outline);
        w.WriteColor("outlineColor", OutlineColor);
        w.WriteColor("rimColor", RimColor);
        w.WriteNumber("rimIntensity", RimIntensity);
        w.WriteNumber("rimPower", RimPower);
        if (ShadowTint is { } tint) w.WriteColor("shadowTint", tint);
        w.WriteBoolean("castShadows", CastShadows);
        w.WriteBoolean("receiveShadows", ReceiveShadows);
        if (Texture.Length > 0) w.WriteString("texture", Texture);
        if (NormalMap.Length > 0)
        {
            w.WriteString("normalMap", NormalMap);
            w.WriteNumber("normalStrength", NormalStrength);
        }
        if (Tiling != Vector2.One) w.WriteVec2("tiling", Tiling);
        if (Shading == Shading.Water)
        {
            w.WriteStartObject("water");
            w.WriteNumber("amplitude", WaveAmplitude);
            w.WriteNumber("frequency", WaveFrequency);
            w.WriteNumber("speed", WaveSpeed);
            w.WriteNumber("scroll", ScrollSpeed);
            if (DeepColor is { } deep) w.WriteColor("deepColor", deep);
            w.WriteColor("foamColor", FoamColor);
            w.WriteNumber("foam", Foam);
            w.WriteNumber("foamWidth", FoamWidth);
            w.WriteNumber("depthFade", DepthFade);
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
        RimColor = d.Col("rimColor", RimColor);
        RimIntensity = Math.Clamp(d.Num("rimIntensity", RimIntensity), 0f, 5f);
        RimPower = Math.Clamp(d.Num("rimPower", RimPower), 0.1f, 32f);
        ShadowTint = ReadTint(d, ShadowTint);
        CastShadows = d.Flag("castShadows", CastShadows);
        ReceiveShadows = d.Flag("receiveShadows", ReceiveShadows);
        if (d.Has("texture")) SetTexture(d.Str("texture"));
        if (d.Has("normalMap")) SetNormalMap(d.Str("normalMap"));
        NormalStrength = Math.Clamp(d.Num("normalStrength", NormalStrength), 0f, 10f);
        if (d.Has("tiling", out var tiling)) Tiling = tiling.ValueKind == JsonValueKind.Number ? new Vector2(tiling.GetSingle()) : d.Vec2("tiling", Tiling);
        if (d.Has("water", out var w))
        {
            Shading = Shading.Water;
            WaveAmplitude = w.Num("amplitude", WaveAmplitude);
            WaveFrequency = w.Num("frequency", WaveFrequency);
            WaveSpeed = w.Num("speed", WaveSpeed);
            ScrollSpeed = w.Num("scroll", ScrollSpeed);
            if (w.Has("deepColor")) DeepColor = w.Col("deepColor", Color);
            FoamColor = w.Col("foamColor", FoamColor);
            Foam = Math.Clamp(w.Num("foam", Foam), 0f, 1f);
            FoamWidth = Math.Clamp(w.Num("foamWidth", FoamWidth), 0f, 50f);
            DepthFade = Math.Clamp(w.Num("depthFade", DepthFade), 0.01f, 500f);
        }
    }

    public static Color? ReadTint(JsonElement d, Color? current) =>
        d.Has("shadowTint", out var v) ? v.ValueKind == JsonValueKind.String && v.GetString() is "" ? null : d.Col("shadowTint", Color.White) : current;
}
