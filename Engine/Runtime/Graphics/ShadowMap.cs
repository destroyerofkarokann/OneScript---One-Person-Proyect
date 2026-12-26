using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Graphics;

public sealed class ShadowSettings
{
    public bool Enabled = true;
    public float Strength = 1f;
    public float Distance = 60f;
    public float Softness = 1f;
    public int Resolution = 2048;

    public void Write(Utf8JsonWriter w)
    {
        w.WriteBoolean("enabled", Enabled);
        w.WriteNumber("strength", Strength);
        w.WriteNumber("distance", Distance);
        w.WriteNumber("softness", Softness);
        w.WriteNumber("resolution", Resolution);
    }

    public void Read(JsonElement d)
    {
        if (d.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            Enabled = d.GetBoolean();
            return;
        }
        if (d.ValueKind != JsonValueKind.Object) throw JsonUtil.Bad("shadows", "true/false u objeto");
        Enabled = d.Flag("enabled", Enabled);
        Strength = Math.Clamp(d.Num("strength", Strength), 0f, 1f);
        Distance = Math.Clamp(d.Num("distance", Distance), 5f, 400f);
        Softness = Math.Clamp(d.Num("softness", Softness), 0f, 6f);
        Resolution = Math.Clamp((int)BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(d.Int("resolution", Resolution), 256, 4096)), 256, 4096);
    }
}

public sealed class ShadowMap : IDisposable
{
    const float LightDistance = 250f;

    RenderTexture2D _target;
    int _resolution;
    bool _failed;

    public Camera3D Camera { get; private set; }
    public Frustum Frustum { get; private set; }
    public Matrix4x4 Matrix { get; private set; }
    public Vector4 Params { get; private set; }
    public uint DepthTexture => _target.Depth.Id;

    public bool Prepare(EnvironmentSystem env, Camera3D view)
    {
        var s = env.Shadows;
        if (!s.Enabled || s.Strength <= 0 || env.SunIntensity <= 0 || _failed) return false;
        if (_resolution != s.Resolution)
        {
            Dispose();
            _target = GpuTarget.Create(s.Resolution, s.Resolution, PixelFormat.UncompressedGrayscale);
            if (_target.Id == 0)
            {
                _failed = true;
                Log.Warn("La GPU no admite el mapa de sombras: las sombras quedan desactivadas");
                return false;
            }
            Raylib.SetTextureFilter(_target.Depth, TextureFilter.Point);
            Raylib.SetTextureWrap(_target.Depth, TextureWrap.Clamp);
            _resolution = s.Resolution;
        }

        var sun = env.SunDirection.LengthSquared() > 1e-6f ? Vector3.Normalize(env.SunDirection) : -Vector3.UnitY;
        var up = MathF.Abs(sun.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY;
        var forward = view.Target - view.Position;
        forward = forward.LengthSquared() > 1e-8f ? Vector3.Normalize(forward) : Vector3.UnitZ;
        float texel = s.Distance / _resolution;

        var right = Vector3.Normalize(Vector3.Cross(sun, up));
        var lightUp = Vector3.Cross(right, sun);
        var center = view.Position + forward * (s.Distance * 0.35f);
        float x = MathF.Round(Vector3.Dot(center, right) / texel) * texel;
        float y = MathF.Round(Vector3.Dot(center, lightUp) / texel) * texel;
        center = right * x + lightUp * y + sun * Vector3.Dot(center, sun);

        Camera = new Camera3D
        {
            Position = center - sun * LightDistance,
            Target = center,
            Up = lightUp,
            FovY = s.Distance,
            Projection = CameraProjection.Orthographic
        };
        Frustum = Frustum.FromCamera(Camera, 1f);
        Params = new Vector4(MathF.Max(s.Softness, 0.01f) / _resolution, s.Strength, texel * 1.5f / ShaderLibrary.FarPlane, texel * 1.6f);
        return true;
    }

    public void Begin()
    {
        Raylib.BeginTextureMode(_target);
        Raylib.ClearBackground(Color.White);
        Raylib.BeginMode3D(Camera);
        Matrix = Rlgl.GetMatrixProjection() * Rlgl.GetMatrixModelview();
    }

    public static void End()
    {
        Raylib.EndMode3D();
        Raylib.EndTextureMode();
    }

    public void Dispose()
    {
        if (_target.Id != 0) Raylib.UnloadRenderTexture(_target);
        _target = default;
        _resolution = 0;
    }
}

static class GpuTarget
{
    public static unsafe RenderTexture2D Create(int width, int height, PixelFormat format, bool depth = true)
    {
        var target = new RenderTexture2D { Id = Rlgl.LoadFramebuffer() };
        if (target.Id == 0) return default;
        Rlgl.EnableFramebuffer(target.Id);
        target.Texture = new Texture2D { Id = Rlgl.LoadTexture(null, width, height, format, 1), Width = width, Height = height, Format = format, Mipmaps = 1 };
        Rlgl.FramebufferAttach(target.Id, target.Texture.Id, FramebufferAttachType.ColorChannel0, FramebufferAttachTextureType.Texture2D, 0);
        if (depth)
        {
            target.Depth = new Texture2D { Id = Rlgl.LoadTextureDepth(width, height, false), Width = width, Height = height, Format = (PixelFormat)19, Mipmaps = 1 };
            Rlgl.FramebufferAttach(target.Id, target.Depth.Id, FramebufferAttachType.Depth, FramebufferAttachTextureType.Texture2D, 0);
        }
        bool complete = Rlgl.FramebufferComplete(target.Id);
        Rlgl.DisableFramebuffer();
        if (complete)
        {
            Raylib.SetTextureFilter(target.Texture, TextureFilter.Bilinear);
            Raylib.SetTextureWrap(target.Texture, TextureWrap.Clamp);
            return target;
        }
        Raylib.UnloadRenderTexture(target);
        return default;
    }
}
