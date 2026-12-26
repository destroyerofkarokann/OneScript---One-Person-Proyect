using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Graphics;

public sealed class PostSettings
{
    public bool Enabled;
    public bool Bloom = true;
    public float BloomThreshold = 0.88f;
    public float BloomIntensity = 0.55f;
    public bool ToneMapping = true;
    public float Exposure = 1f;
    public bool Fxaa = true;

    public void Write(Utf8JsonWriter w)
    {
        w.WriteBoolean("enabled", Enabled);
        w.WriteBoolean("bloom", Bloom);
        w.WriteNumber("bloomThreshold", BloomThreshold);
        w.WriteNumber("bloomIntensity", BloomIntensity);
        w.WriteBoolean("toneMapping", ToneMapping);
        w.WriteNumber("exposure", Exposure);
        w.WriteBoolean("fxaa", Fxaa);
    }

    public void Read(JsonElement d)
    {
        if (d.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            Enabled = d.GetBoolean();
            return;
        }
        if (d.ValueKind != JsonValueKind.Object) throw JsonUtil.Bad("post", "true/false u objeto");
        Enabled = d.Flag("enabled", Enabled);
        Bloom = d.Flag("bloom", Bloom);
        BloomThreshold = Math.Clamp(d.Num("bloomThreshold", BloomThreshold), 0f, 10f);
        BloomIntensity = Math.Clamp(d.Num("bloomIntensity", BloomIntensity), 0f, 5f);
        ToneMapping = d.Flag("toneMapping", ToneMapping);
        Exposure = Math.Clamp(d.Num("exposure", Exposure), 0.05f, 10f);
        Fxaa = d.Flag("fxaa", Fxaa);
    }
}

public sealed class PostProcessPipeline : IDisposable
{
    struct Pass
    {
        public Shader Shader;
        public bool Valid;
        public int Resolution, Source, Depth, Bloom, Threshold, Direction, Params;
    }

    Pass _bright, _blur, _composite, _fxaa, _depthCopy;
    RenderTexture2D _scene, _ldr, _bloomA, _bloomB, _depth;
    int _width, _height;
    bool _initialized, _failed;

    public bool Ready
    {
        get
        {
            Init();
            return !_failed && _composite.Valid;
        }
    }

    public RenderTexture2D Scene => _scene;
    public uint DepthTexture => _depth.Texture.Id;

    void Init()
    {
        if (_initialized) return;
        _initialized = true;
        _bright = Load("Bloom", ShaderSources.BrightFragment);
        _blur = Load("Blur", ShaderSources.BlurFragment);
        _composite = Load("Composite", ShaderSources.CompositeFragment);
        _fxaa = Load("Fxaa", ShaderSources.FxaaFragment);
        _depthCopy = Load("DepthCopy", ShaderSources.DepthCopyFragment);
    }

    static Pass Load(string name, string fragment)
    {
        var p = new Pass { Shader = Raylib.LoadShaderFromMemory(null, ShaderLibrary.Header + fragment) };
        p.Valid = p.Shader.Id != 0 && p.Shader.Id != Rlgl.GetShaderIdDefault();
        if (!p.Valid)
        {
            Log.Error($"No se pudo compilar el shader de postproceso {name}");
            return p;
        }
        p.Resolution = Raylib.GetShaderLocation(p.Shader, "resolution");
        p.Source = Raylib.GetShaderLocation(p.Shader, "sourceTexture");
        p.Depth = Raylib.GetShaderLocation(p.Shader, "depthTexture");
        p.Bloom = Raylib.GetShaderLocation(p.Shader, "bloomTexture");
        p.Threshold = Raylib.GetShaderLocation(p.Shader, "threshold");
        p.Direction = Raylib.GetShaderLocation(p.Shader, "direction");
        p.Params = Raylib.GetShaderLocation(p.Shader, "postParams");
        return p;
    }

    public bool Resize(int width, int height)
    {
        if (!Ready) return false;
        if (width == _width && height == _height) return true;
        Release();
        int halfW = Math.Max(1, width / 2), halfH = Math.Max(1, height / 2);
        _scene = GpuTarget.Create(width, height, PixelFormat.UncompressedR16G16B16A16);
        _ldr = GpuTarget.Create(width, height, PixelFormat.UncompressedR8G8B8A8);
        _bloomA = GpuTarget.Create(halfW, halfH, PixelFormat.UncompressedR16G16B16A16, false);
        _bloomB = GpuTarget.Create(halfW, halfH, PixelFormat.UncompressedR16G16B16A16, false);
        _depth = GpuTarget.Create(width, height, PixelFormat.UncompressedR32, false);
        if (_scene.Id == 0 || _ldr.Id == 0 || _bloomA.Id == 0 || _bloomB.Id == 0 || _depth.Id == 0)
        {
            Release();
            _failed = true;
            Log.Warn("La GPU no admite los buffers HDR: el postproceso queda desactivado");
            return false;
        }
        Raylib.SetTextureFilter(_depth.Texture, TextureFilter.Point);
        _width = width;
        _height = height;
        return true;
    }

    public void CopyDepth()
    {
        if (!_depthCopy.Valid) return;
        Raylib.BeginTextureMode(_depth);
        Start(_depthCopy, _width, _height);
        Raylib.SetShaderValueTexture(_depthCopy.Shader, _depthCopy.Depth, _scene.Depth);
        Finish(_width, _height);
        Raylib.EndTextureMode();
    }

    public void Apply(PostSettings settings, RenderTexture2D? output)
    {
        bool bloom = settings.Enabled && settings.Bloom && settings.BloomIntensity > 0 && _bright.Valid && _blur.Valid;
        bool fxaa = settings.Fxaa && _fxaa.Valid;
        if (bloom) Bloom(settings.BloomThreshold);

        Open(fxaa ? _ldr : output);
        Start(_composite, _width, _height);
        Raylib.SetShaderValue(_composite.Shader, _composite.Params,
            new Vector4(bloom ? settings.BloomIntensity : 0f, settings.Enabled && settings.ToneMapping ? 1f : 0f, settings.Exposure, 0f), ShaderUniformDataType.Vec4);
        Raylib.SetShaderValueTexture(_composite.Shader, _composite.Source, _scene.Texture);
        Raylib.SetShaderValueTexture(_composite.Shader, _composite.Depth, _scene.Depth);
        if (bloom) Raylib.SetShaderValueTexture(_composite.Shader, _composite.Bloom, _bloomA.Texture);
        FinishWithDepth(_width, _height);
        if (!fxaa) return;

        Raylib.EndTextureMode();
        Open(output);
        Start(_fxaa, _width, _height);
        Raylib.SetShaderValueTexture(_fxaa.Shader, _fxaa.Source, _ldr.Texture);
        Raylib.SetShaderValueTexture(_fxaa.Shader, _fxaa.Depth, _scene.Depth);
        FinishWithDepth(_width, _height);
    }

    static void Open(RenderTexture2D? target)
    {
        if (target is { } t) Raylib.BeginTextureMode(t);
        Raylib.ClearBackground(Color.Black);
    }

    void Bloom(float threshold)
    {
        int w = _bloomA.Texture.Width, h = _bloomA.Texture.Height;
        Raylib.BeginTextureMode(_bloomA);
        Start(_bright, w, h);
        Raylib.SetShaderValue(_bright.Shader, _bright.Threshold, threshold, ShaderUniformDataType.Float);
        Raylib.SetShaderValueTexture(_bright.Shader, _bright.Source, _scene.Texture);
        Finish(w, h);
        Raylib.EndTextureMode();
        for (int i = 0; i < 3; i++)
        {
            float spread = 1f + i;
            Blur(_bloomA, _bloomB, new Vector2(spread, 0), w, h);
            Blur(_bloomB, _bloomA, new Vector2(0, spread), w, h);
        }
    }

    void Blur(RenderTexture2D from, RenderTexture2D to, Vector2 direction, int w, int h)
    {
        Raylib.BeginTextureMode(to);
        Start(_blur, w, h);
        Raylib.SetShaderValue(_blur.Shader, _blur.Direction, direction, ShaderUniformDataType.Vec2);
        Raylib.SetShaderValueTexture(_blur.Shader, _blur.Source, from.Texture);
        Finish(w, h);
        Raylib.EndTextureMode();
    }

    static void Start(in Pass p, int width, int height)
    {
        Raylib.BeginShaderMode(p.Shader);
        Raylib.SetShaderValue(p.Shader, p.Resolution, new Vector2(width, height), ShaderUniformDataType.Vec2);
    }

    static void Finish(int width, int height)
    {
        Raylib.DrawRectangle(0, 0, width, height, Color.White);
        Raylib.EndShaderMode();
    }

    static void FinishWithDepth(int width, int height)
    {
        Rlgl.EnableDepthTest();
        Finish(width, height);
        Rlgl.DisableDepthTest();
    }

    void Release()
    {
        Unload(ref _scene);
        Unload(ref _ldr);
        Unload(ref _bloomA);
        Unload(ref _bloomB);
        Unload(ref _depth);
        _width = _height = 0;
    }

    static void Unload(ref RenderTexture2D target)
    {
        if (target.Id != 0) Raylib.UnloadRenderTexture(target);
        target = default;
    }

    static void Unload(ref Pass p)
    {
        if (p.Valid) Raylib.UnloadShader(p.Shader);
        p = default;
    }

    public void Dispose()
    {
        Release();
        Unload(ref _bright);
        Unload(ref _blur);
        Unload(ref _composite);
        Unload(ref _fxaa);
        Unload(ref _depthCopy);
    }
}
