using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Graphics;

public enum LightType { Point, Spot, Directional }

public sealed class LightComponent : Component
{
    public override string TypeName => "Light";

    public LightType Type = LightType.Point;
    public Color Color = new(255, 236, 200, 255);
    public float Intensity = 1.5f;
    public float Range = 10f;
    public float SpotAngle = 45f;

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("kind", Type.ToString().ToLowerInvariant());
        w.WriteColor("color", Color);
        w.WriteNumber("intensity", Intensity);
        w.WriteNumber("range", Range);
        w.WriteNumber("spotAngle", SpotAngle);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        if (d.Has("kind"))
            Type = Enum.TryParse<LightType>(d.Str("kind"), true, out var t) && Enum.IsDefined(t) ? t : throw JsonUtil.Bad("kind", "point, spot o directional");
        Color = d.Col("color", Color);
        Intensity = Math.Clamp(d.Num("intensity", Intensity), 0f, 100f);
        Range = Math.Clamp(d.Num("range", Range), 0.01f, 1000f);
        SpotAngle = Math.Clamp(d.Num("spotAngle", SpotAngle), 1f, 170f);
        Enabled = d.Flag("enabled", Enabled);
    }
}

public sealed class LightSet
{
    public const int Max = 8;

    readonly float[] _scores = new float[Max];
    public readonly Vector4[] Positions = new Vector4[Max];
    public readonly Vector4[] Directions = new Vector4[Max];
    public readonly Vector4[] Colors = new Vector4[Max];
    public int Count { get; private set; }

    public void Clear() => Count = 0;

    public void Add(LightComponent light, Vector3 eye, in Frustum frustum)
    {
        if (!light.Enabled || light.Intensity <= 0) return;
        var p = light.Entity.WorldPosition;
        bool sun = light.Type == LightType.Directional;
        if (!sun && !frustum.Intersects(p, light.Range)) return;
        float score = sun ? float.MinValue : Vector3.Distance(eye, p) - light.Range;

        int slot = Count;
        if (Count == Max)
        {
            slot = 0;
            for (int i = 1; i < Max; i++)
                if (_scores[i] > _scores[slot]) slot = i;
            if (_scores[slot] <= score) return;
        }
        else Count++;
        _scores[slot] = score;
        Positions[slot] = new Vector4(p, (float)light.Type);
        Directions[slot] = new Vector4(light.Entity.Forward, MathF.Cos(light.SpotAngle * 0.5f * MathUtil.Deg2Rad));
        Colors[slot] = new Vector4(EnvironmentSystem.Rgb(light.Color) * light.Intensity, light.Range);
    }
}
