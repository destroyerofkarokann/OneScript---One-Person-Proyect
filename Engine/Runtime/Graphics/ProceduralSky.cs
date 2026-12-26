using System.Numerics;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Graphics;

public sealed class ProceduralSky : IDisposable
{
    Shader _shader;
    bool _initialized, _valid;
    int _resolution, _forward, _right, _up, _zenith, _horizon, _ground, _sunColor, _sunDirection, _params;

    bool Ready
    {
        get
        {
            if (_initialized) return _valid;
            _initialized = true;
            _shader = Raylib.LoadShaderFromMemory(null, ShaderLibrary.Header + ShaderSources.SkyFragment);
            _valid = _shader.Id != 0 && _shader.Id != Rlgl.GetShaderIdDefault();
            if (!_valid)
            {
                Log.Error("No se pudo compilar el shader del cielo: se usara el degradado simple");
                return false;
            }
            _resolution = Raylib.GetShaderLocation(_shader, "resolution");
            _forward = Raylib.GetShaderLocation(_shader, "camForward");
            _right = Raylib.GetShaderLocation(_shader, "camRight");
            _up = Raylib.GetShaderLocation(_shader, "camUp");
            _zenith = Raylib.GetShaderLocation(_shader, "zenithColor");
            _horizon = Raylib.GetShaderLocation(_shader, "horizonColor");
            _ground = Raylib.GetShaderLocation(_shader, "groundColor");
            _sunColor = Raylib.GetShaderLocation(_shader, "sunColor");
            _sunDirection = Raylib.GetShaderLocation(_shader, "sunDirection");
            _params = Raylib.GetShaderLocation(_shader, "skyParams");
            return true;
        }
    }

    public void Draw(EnvironmentSystem env, Camera3D cam, int width, int height, float time)
    {
        if (cam.Projection == CameraProjection.Orthographic || !Ready)
        {
            env.DrawSkybox(cam, width, height);
            return;
        }
        Raylib.ClearBackground(env.SkyHorizon);
        var forward = cam.Target - cam.Position;
        forward = forward.LengthSquared() > 1e-8f ? Vector3.Normalize(forward) : Vector3.UnitZ;
        var right = Vector3.Cross(forward, cam.Up);
        right = right.LengthSquared() > 1e-8f ? Vector3.Normalize(right) : Vector3.UnitX;
        var up = Vector3.Cross(right, forward);
        float half = MathF.Tan(Math.Clamp(cam.FovY, 1f, 179f) * MathUtil.Deg2Rad * 0.5f);
        var sun = env.SunDirection.LengthSquared() > 1e-6f ? Vector3.Normalize(env.SunDirection) : -Vector3.UnitY;

        Raylib.BeginShaderMode(_shader);
        Raylib.SetShaderValue(_shader, _resolution, new Vector2(width, height), ShaderUniformDataType.Vec2);
        Set(_forward, forward);
        Set(_right, right * (half * width / MathF.Max(height, 1)));
        Set(_up, up * half);
        Set(_zenith, EnvironmentSystem.Rgb(env.SkyTop));
        Set(_horizon, EnvironmentSystem.Rgb(env.SkyHorizon));
        Set(_ground, EnvironmentSystem.Rgb(env.SkyGround));
        Set(_sunColor, EnvironmentSystem.Rgb(env.SunColor) * env.SunIntensity);
        Set(_sunDirection, sun);
        Raylib.SetShaderValue(_shader, _params,
            new Vector4(env.SunSize > 0 ? MathF.Cos(env.SunSize * MathUtil.Deg2Rad) : 1f, env.SunGlow, env.Stars, time), ShaderUniformDataType.Vec4);
        Raylib.DrawRectangle(0, 0, width, height, Color.White);
        Raylib.EndShaderMode();
    }

    void Set(int loc, Vector3 v)
    {
        if (loc >= 0) Raylib.SetShaderValue(_shader, loc, v, ShaderUniformDataType.Vec3);
    }

    public void Dispose()
    {
        if (_valid) Raylib.UnloadShader(_shader);
        _valid = false;
    }
}
