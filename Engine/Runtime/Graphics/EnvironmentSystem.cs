using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Graphics;

public sealed class EnvironmentSystem
{
    public Vector3 SunDirection;
    public Color SunColor;
    public float SunIntensity;
    public Color AmbientColor;
    public Color ShadowColor;
    public Color FogColor;
    public float FogDensity;
    public bool FogEnabled;
    public Color SkyTop;
    public Color SkyHorizon;
    public Color SkyGround;
    public float SunSize;
    public float SunGlow;
    public float Stars;
    public float CelSoftness;
    public PostSettings Post = new();
    public ShadowSettings Shadows = new();

    public static readonly string[] SkyPresets = { "day", "sunset", "night" };

    public EnvironmentSystem() => Reset();

    public void Reset()
    {
        ApplySky("day");
        CelSoftness = 0.03f;
        Post = new PostSettings();
        Shadows = new ShadowSettings();
    }

    public void ApplySky(string preset)
    {
        switch (preset.ToLowerInvariant())
        {
            case "day": Day(); break;
            case "sunset": Sunset(); break;
            case "night": Night(); break;
            default: throw JsonUtil.Bad("preset", string.Join(", ", SkyPresets));
        }
    }

    void Day()
    {
        SunDirection = Vector3.Normalize(new Vector3(-0.4f, -1f, -0.3f));
        SunColor = new Color(255, 244, 222, 255);
        SunIntensity = 1f;
        AmbientColor = new Color(96, 104, 124, 255);
        ShadowColor = new Color(120, 128, 168, 255);
        FogColor = new Color(196, 216, 236, 255);
        FogDensity = 0.004f;
        FogEnabled = true;
        SkyTop = new Color(64, 124, 206, 255);
        SkyHorizon = new Color(196, 216, 236, 255);
        SkyGround = new Color(86, 90, 96, 255);
        SunSize = 2f;
        SunGlow = 1f;
        Stars = 0f;
    }

    void Sunset()
    {
        SunDirection = Vector3.Normalize(new Vector3(-0.75f, -0.32f, -0.5f));
        SunColor = new Color(255, 182, 118, 255);
        SunIntensity = 1.15f;
        AmbientColor = new Color(116, 92, 112, 255);
        ShadowColor = new Color(122, 92, 142, 255);
        FogColor = new Color(238, 164, 128, 255);
        FogDensity = 0.005f;
        FogEnabled = true;
        SkyTop = new Color(66, 72, 148, 255);
        SkyHorizon = new Color(255, 164, 112, 255);
        SkyGround = new Color(96, 70, 78, 255);
        SunSize = 3.2f;
        SunGlow = 1.6f;
        Stars = 0f;
    }

    void Night()
    {
        SunDirection = Vector3.Normalize(new Vector3(0.45f, -0.75f, -0.5f));
        SunColor = new Color(150, 176, 232, 255);
        SunIntensity = 0.62f;
        AmbientColor = new Color(48, 56, 92, 255);
        ShadowColor = new Color(46, 54, 104, 255);
        FogColor = new Color(30, 40, 78, 255);
        FogDensity = 0.006f;
        FogEnabled = true;
        SkyTop = new Color(8, 12, 36, 255);
        SkyHorizon = new Color(38, 50, 96, 255);
        SkyGround = new Color(14, 16, 30, 255);
        SunSize = 1.6f;
        SunGlow = 0.6f;
        Stars = 1f;
    }

    public LightingParams Lighting(Vector3 viewPosition, float time) => new()
    {
        SunDirection = SunDirection,
        SunColor = Rgb(SunColor) * SunIntensity,
        Ambient = Rgb(AmbientColor),
        Shadow = Rgb(ShadowColor),
        FogColor = Rgb(FogColor),
        FogDensity = FogEnabled ? FogDensity : 0f,
        ViewPosition = viewPosition,
        Time = time,
        CelSoftness = CelSoftness
    };

    public void DrawSkybox(Camera3D cam, int width, int height)
    {
        Raylib.ClearBackground(SkyTop);
        if (cam.Projection == CameraProjection.Orthographic)
        {
            Raylib.DrawRectangleGradientV(0, 0, width, height, SkyTop, SkyHorizon);
            return;
        }
        var fwd = cam.Target - cam.Position;
        float len = fwd.Length();
        float pitch = len > 1e-6f ? MathF.Asin(Math.Clamp(fwd.Y / len, -1f, 1f)) : 0;
        float half = MathF.Max(cam.FovY, 1f) * MathUtil.Deg2Rad * 0.5f;
        float horizon = height * 0.5f + MathF.Tan(pitch) / MathF.Tan(half) * height * 0.5f;
        int hy = (int)Math.Clamp(horizon, -height * 8f, height * 9f);
        int band = Math.Max(height, 1);
        Raylib.DrawRectangleGradientV(0, hy - band, width, band, SkyTop, SkyHorizon);
        Raylib.DrawRectangleGradientV(0, hy, width, band / 3, SkyHorizon, SkyGround);
        Raylib.DrawRectangle(0, hy + band / 3, width, height * 10, SkyGround);
    }

    public void Write(Utf8JsonWriter w)
    {
        w.WriteVec3("sunDirection", SunDirection);
        w.WriteColor("sunColor", SunColor);
        w.WriteNumber("sunIntensity", SunIntensity);
        w.WriteColor("ambient", AmbientColor);
        w.WriteColor("shadowColor", ShadowColor);
        w.WriteBoolean("fog", FogEnabled);
        w.WriteColor("fogColor", FogColor);
        w.WriteNumber("fogDensity", FogDensity);
        w.WriteColor("skyTop", SkyTop);
        w.WriteColor("skyHorizon", SkyHorizon);
        w.WriteColor("skyGround", SkyGround);
        w.WriteNumber("sunSize", SunSize);
        w.WriteNumber("sunGlow", SunGlow);
        w.WriteNumber("stars", Stars);
        w.WriteNumber("celSoftness", CelSoftness);
        w.WriteStartObject("shadows");
        Shadows.Write(w);
        w.WriteEndObject();
        w.WriteStartObject("post");
        Post.Write(w);
        w.WriteEndObject();
    }

    public void Read(JsonElement d)
    {
        if (d.Flag("reset")) Reset();
        if (d.Has("preset")) ApplySky(d.Str("preset"));
        SunSize = Math.Clamp(d.Num("sunSize", SunSize), 0f, 45f);
        SunGlow = Math.Clamp(d.Num("sunGlow", SunGlow), 0f, 5f);
        Stars = Math.Clamp(d.Num("stars", Stars), 0f, 3f);
        CelSoftness = Math.Clamp(d.Num("celSoftness", CelSoftness), 0.001f, 0.4f);
        if (d.Has("shadows", out var shadows)) Shadows.Read(shadows);
        if (d.Has("post", out var post)) Post.Read(post);
        SunDirection = d.Vec3("sunDirection", SunDirection);
        SunColor = d.Col("sunColor", SunColor);
        SunIntensity = d.Num("sunIntensity", SunIntensity);
        AmbientColor = d.Col("ambient", AmbientColor);
        ShadowColor = d.Col("shadowColor", ShadowColor);
        FogEnabled = d.Flag("fog", FogEnabled);
        FogColor = d.Col("fogColor", FogColor);
        FogDensity = MathF.Max(0, d.Num("fogDensity", FogDensity));
        SkyTop = d.Col("skyTop", SkyTop);
        SkyHorizon = d.Col("skyHorizon", SkyHorizon);
        SkyGround = d.Col("skyGround", SkyGround);
        if (d.Has("sky", out var sky) && sky.ValueKind == JsonValueKind.Array && sky.GetArrayLength() == 3)
        {
            SkyTop = JsonUtil.ParseColor(sky[0].GetString() ?? "", "sky[0]");
            SkyHorizon = JsonUtil.ParseColor(sky[1].GetString() ?? "", "sky[1]");
            SkyGround = JsonUtil.ParseColor(sky[2].GetString() ?? "", "sky[2]");
        }
    }

    public static Vector3 Rgb(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f);
}
