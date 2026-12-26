using System.Numerics;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Graphics;

public enum Shading { Lit, Cel, Unlit, Water }

public struct LightingParams
{
    public Vector3 SunDirection;
    public Vector3 SunColor;
    public Vector3 Ambient;
    public Vector3 Shadow;
    public Vector3 FogColor;
    public float FogDensity;
    public Vector3 ViewPosition;
    public float Time;
    public float CelSoftness;
}

public readonly record struct Surface(Vector4 Rim, float RimPower, Vector4 ShadowTint, float Receive, Vector2 Tiling, float NormalStrength)
{
    public static readonly Surface Plain = new(Vector4.Zero, 3f, Vector4.Zero, 1f, Vector2.One, 0f);
}

public readonly record struct WaterLook(Vector4 Wave, Vector4 Deep, Vector4 Foam, float FoamWidth);

public sealed class ShaderLibrary : IDisposable
{
    sealed class Program
    {
        public Shader Shader;
        public bool Valid;
        public int SunDirection, SunColor, Ambient, Shadow, View, FogColor, FogDensity, Time, Wave, OutlineWidth, OutlineColor;
        public int CelSoftness, Rim, RimPower, ShadowTint, Receive, Tiling, NormalStrength;
        public int ShadowMap, LightMatrix, ShadowParams, SceneDepth, DepthParams, Resolution, Deep, Foam;
        public int LightCount, LightPosition, LightDirection, LightColor, Lights;
        public Surface Surface;
        public bool HasSurface;
    }

    const int InstancedLit = 4;
    const int InstancedCel = 5;
    const int ShadowSlot = 12;
    const int DepthSlot = 13;

    readonly Program[] _programs = new Program[6];
    readonly Program _outline = new();
    Material _outlineMaterial, _shadowMaterial, _shadowInstancedMaterial;
    Program? _shadow, _shadowInstanced;
    bool _initialized;
    float _depthEnabled;

    public const float NearPlane = 0.01f;
    public const float FarPlane = 1000f;

    public bool OutlineReady => _outline.Valid;
    public Material OutlineMaterial => _outlineMaterial;
    public bool ShadowsReady => _shadow is { Valid: true };
    public bool ShadowInstancingReady => _shadowInstanced is { Valid: true };
    public Material ShadowMaterial => _shadowMaterial;
    public Material ShadowInstancedMaterial => _shadowInstancedMaterial;

    public static string Header => OperatingSystem.IsAndroid() || OperatingSystem.IsIOS()
        ? "#version 300 es\nprecision highp float;\nprecision highp sampler2D;\n"
        : "#version 330\n";

    public void Init()
    {
        if (_initialized) return;
        _initialized = true;
        _programs[(int)Shading.Lit] = Load("Lit", ShaderSources.StandardVertex, ShaderSources.LitFragment);
        _programs[(int)Shading.Cel] = Load("Cel", ShaderSources.StandardVertex, ShaderSources.CelFragment);
        _programs[(int)Shading.Unlit] = Load("Unlit", ShaderSources.StandardVertex, ShaderSources.UnlitFragment);
        _programs[(int)Shading.Water] = Load("Water", ShaderSources.WaterVertex, ShaderSources.WaterFragment);
        _programs[InstancedLit] = LoadInstanced("InstancedLit", ShaderSources.LitFragment);
        _programs[InstancedCel] = LoadInstanced("InstancedCel", ShaderSources.CelFragment);
        var outline = Load("Outline", ShaderSources.OutlineVertex, ShaderSources.OutlineFragment);
        _outline.Shader = outline.Shader;
        _outline.Valid = outline.Valid;
        _outline.OutlineWidth = outline.OutlineWidth;
        _outline.OutlineColor = outline.OutlineColor;
        _outline.View = outline.View;
        _outline.FogColor = outline.FogColor;
        _outline.FogDensity = outline.FogDensity;
        if (_outline.Valid)
        {
            _outlineMaterial = Raylib.LoadMaterialDefault();
            _outlineMaterial.Shader = _outline.Shader;
        }
        _shadow = Load("Shadow", ShaderSources.ShadowVertex, ShaderSources.ShadowFragment);
        _shadowInstanced = LoadInstanced("ShadowInstanced", ShaderSources.ShadowFragment, ShaderSources.ShadowInstancedVertex);
        if (_shadow.Valid)
        {
            _shadowMaterial = Raylib.LoadMaterialDefault();
            _shadowMaterial.Shader = _shadow.Shader;
        }
        if (_shadowInstanced.Valid)
        {
            _shadowInstancedMaterial = Raylib.LoadMaterialDefault();
            _shadowInstancedMaterial.Shader = _shadowInstanced.Shader;
        }
    }

    static Program Load(string name, string vs, string fs)
    {
        var p = new Program { Shader = Raylib.LoadShaderFromMemory(Header + vs, Header + fs) };
        p.Valid = p.Shader.Id != 0 && p.Shader.Id != Rlgl.GetShaderIdDefault();
        if (!p.Valid)
        {
            Log.Error($"No se pudo compilar el shader {name}: se usara el shader por defecto");
            return p;
        }
        p.SunDirection = Raylib.GetShaderLocation(p.Shader, "sunDirection");
        p.SunColor = Raylib.GetShaderLocation(p.Shader, "sunColor");
        p.Ambient = Raylib.GetShaderLocation(p.Shader, "ambientColor");
        p.Shadow = Raylib.GetShaderLocation(p.Shader, "shadowColor");
        p.View = Raylib.GetShaderLocation(p.Shader, "viewPosition");
        p.FogColor = Raylib.GetShaderLocation(p.Shader, "fogColor");
        p.FogDensity = Raylib.GetShaderLocation(p.Shader, "fogDensity");
        p.Time = Raylib.GetShaderLocation(p.Shader, "time");
        p.Wave = Raylib.GetShaderLocation(p.Shader, "waveParams");
        p.OutlineWidth = Raylib.GetShaderLocation(p.Shader, "outlineWidth");
        p.OutlineColor = Raylib.GetShaderLocation(p.Shader, "outlineColor");
        p.CelSoftness = Raylib.GetShaderLocation(p.Shader, "celSoftness");
        p.Rim = Raylib.GetShaderLocation(p.Shader, "rimColor");
        p.RimPower = Raylib.GetShaderLocation(p.Shader, "rimPower");
        p.ShadowTint = Raylib.GetShaderLocation(p.Shader, "shadowTint");
        p.Receive = Raylib.GetShaderLocation(p.Shader, "receiveShadow");
        p.Tiling = Raylib.GetShaderLocation(p.Shader, "uvScale");
        p.NormalStrength = Raylib.GetShaderLocation(p.Shader, "normalStrength");
        p.ShadowMap = Raylib.GetShaderLocation(p.Shader, "shadowMap");
        p.LightMatrix = Raylib.GetShaderLocation(p.Shader, "lightMatrix");
        p.ShadowParams = Raylib.GetShaderLocation(p.Shader, "shadowParams");
        p.SceneDepth = Raylib.GetShaderLocation(p.Shader, "sceneDepth");
        p.DepthParams = Raylib.GetShaderLocation(p.Shader, "depthParams");
        p.Resolution = Raylib.GetShaderLocation(p.Shader, "resolution");
        p.Deep = Raylib.GetShaderLocation(p.Shader, "waterDeep");
        p.Foam = Raylib.GetShaderLocation(p.Shader, "waterFoam");
        p.LightCount = Raylib.GetShaderLocation(p.Shader, "lightCount");
        p.LightPosition = Raylib.GetShaderLocation(p.Shader, "lightPosition");
        p.LightDirection = Raylib.GetShaderLocation(p.Shader, "lightDirection");
        p.LightColor = Raylib.GetShaderLocation(p.Shader, "lightColor");

        if (p.ShadowMap >= 0) Raylib.SetShaderValue(p.Shader, p.ShadowMap, ShadowSlot, ShaderUniformDataType.Int);
        if (p.SceneDepth >= 0) Raylib.SetShaderValue(p.Shader, p.SceneDepth, DepthSlot, ShaderUniformDataType.Int);
        Apply(p, Surface.Plain);
        return p;
    }

    static unsafe Program LoadInstanced(string name, string fs, string vs = ShaderSources.InstancedVertex)
    {
        var p = Load(name, vs, fs);
        if (p.Valid) p.Shader.Locs[(int)ShaderLocationIndex.MatrixModel] = Raylib.GetShaderLocationAttrib(p.Shader, "instanceTransform");
        return p;
    }

    public bool InstancingReady => _programs[InstancedLit]?.Valid == true;

    public Shader GetInstanced(Shading s)
    {
        var p = _programs[s == Shading.Cel && _programs[InstancedCel]?.Valid == true ? InstancedCel : InstancedLit];
        return p is { Valid: true } ? p.Shader : Get(s);
    }

    public bool IsValid(Shading s) => _programs[(int)s]?.Valid == true;

    public Shader Get(Shading s)
    {
        var p = _programs[(int)s];
        if (p is { Valid: true }) return p.Shader;
        var lit = _programs[(int)Shading.Lit];
        return lit is { Valid: true } ? lit.Shader : DefaultShader();
    }

    static unsafe Shader DefaultShader() => new() { Id = Rlgl.GetShaderIdDefault(), Locs = Rlgl.GetShaderLocsDefault() };

    public void SetLighting(in LightingParams l)
    {
        var dir = l.SunDirection.LengthSquared() > 1e-6f ? Vector3.Normalize(l.SunDirection) : -Vector3.UnitY;
        foreach (var p in _programs)
        {
            if (p is not { Valid: true }) continue;
            Set(p.Shader, p.SunDirection, dir);
            Set(p.Shader, p.SunColor, l.SunColor);
            Set(p.Shader, p.Ambient, l.Ambient);
            Set(p.Shader, p.Shadow, l.Shadow);
            Set(p.Shader, p.View, l.ViewPosition);
            Set(p.Shader, p.FogColor, l.FogColor);
            SetF(p.Shader, p.FogDensity, l.FogDensity);
            SetF(p.Shader, p.Time, l.Time);
            SetF(p.Shader, p.CelSoftness, l.CelSoftness);
        }
        if (_outline.Valid)
        {
            Set(_outline.Shader, _outline.View, l.ViewPosition);
            Set(_outline.Shader, _outline.FogColor, l.FogColor);
            SetF(_outline.Shader, _outline.FogDensity, l.FogDensity);
        }
    }

    public void SetSurface(Shading s, in Surface surface)
    {
        if (_programs[(int)s] is { Valid: true } p) Apply(p, surface);
    }

    public void SetSurfaceInstanced(Shading s, in Surface surface)
    {
        if (_programs[s == Shading.Cel ? InstancedCel : InstancedLit] is { Valid: true } p) Apply(p, surface);
    }

    static void Apply(Program p, in Surface s)
    {
        if (p.HasSurface && p.Surface == s) return;
        p.Surface = s;
        p.HasSurface = true;
        Set4(p.Shader, p.Rim, s.Rim);
        SetF(p.Shader, p.RimPower, s.RimPower);
        Set4(p.Shader, p.ShadowTint, s.ShadowTint);
        SetF(p.Shader, p.Receive, s.Receive);
        Set2(p.Shader, p.Tiling, s.Tiling);
        SetF(p.Shader, p.NormalStrength, s.NormalStrength);
    }

    public void SetLights(LightSet? set)
    {
        int count = set?.Count ?? 0;
        foreach (var p in _programs)
        {
            if (p is not { Valid: true } || p.LightCount < 0 || (count == 0 && p.Lights == 0)) continue;
            p.Lights = count;
            Raylib.SetShaderValue(p.Shader, p.LightCount, count, ShaderUniformDataType.Int);
            if (count == 0) continue;
            Raylib.SetShaderValueV(p.Shader, p.LightPosition, set!.Positions, ShaderUniformDataType.Vec4, count);
            Raylib.SetShaderValueV(p.Shader, p.LightDirection, set.Directions, ShaderUniformDataType.Vec4, count);
            Raylib.SetShaderValueV(p.Shader, p.LightColor, set.Colors, ShaderUniformDataType.Vec4, count);
        }
    }

    public void SetShadow(ShadowMap? map)

    {
        foreach (var p in _programs)
        {
            if (p is not { Valid: true } || p.ShadowParams < 0) continue;
            Set4(p.Shader, p.ShadowParams, map?.Params ?? Vector4.Zero);
            if (map != null && p.LightMatrix >= 0) Raylib.SetShaderValueMatrix(p.Shader, p.LightMatrix, map.Matrix);
        }
        if (map != null) Bind(ShadowSlot, map.DepthTexture);
    }

    static void Bind(int slot, uint texture)
    {
        Rlgl.ActiveTextureSlot(slot);
        Rlgl.EnableTexture(texture);
        Rlgl.ActiveTextureSlot(0);
    }

    public void SetSceneDepth(uint texture, int width, int height)
    {
        if (_programs[(int)Shading.Water] is not { Valid: true } p) return;
        _depthEnabled = texture != 0 ? 1f : 0f;
        Set2(p.Shader, p.Resolution, new Vector2(width, height));
        if (texture != 0) Bind(DepthSlot, texture);
    }

    public void SetWater(in WaterLook look)
    {
        if (_programs[(int)Shading.Water] is not { Valid: true } p) return;
        Set4(p.Shader, p.Wave, look.Wave);
        Set4(p.Shader, p.Deep, look.Deep);
        Set4(p.Shader, p.Foam, look.Foam);
        Set4(p.Shader, p.DepthParams, new Vector4(_depthEnabled, NearPlane, FarPlane, look.FoamWidth));
    }
    public void SetOutline(float width, Color color)
    {
        if (!_outline.Valid) return;
        SetF(_outline.Shader, _outline.OutlineWidth, width);
        if (_outline.OutlineColor >= 0)
            Raylib.SetShaderValue(_outline.Shader, _outline.OutlineColor,
                new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f), ShaderUniformDataType.Vec4);
    }

    public static unsafe void Assign(Model model, Shader shader)
    {
        for (int i = 0; i < model.MaterialCount; i++) model.Materials[i].Shader = shader;
    }

    public void DrawOutline(ModelAsset asset, in Matrix4x4 raylibTransform, float width, Color color)
    {
        if (!_outline.Valid || asset.OutlineMeshes is not { Length: > 0 } meshes) return;
        SetOutline(width, color);
        for (int i = 0; i < meshes.Length; i++) Raylib.DrawMesh(meshes[i], _outlineMaterial, raylibTransform);
    }

    public static void BeginOutlinePass()
    {
        Rlgl.DrawRenderBatchActive();
        Rlgl.SetCullFace(0);
    }

    public static void EndOutlinePass()
    {
        Rlgl.DrawRenderBatchActive();
        Rlgl.SetCullFace(1);
    }

    static void Set(Shader s, int loc, Vector3 v)
    {
        if (loc >= 0) Raylib.SetShaderValue(s, loc, v, ShaderUniformDataType.Vec3);
    }

    static void Set2(Shader s, int loc, Vector2 v)
    {
        if (loc >= 0) Raylib.SetShaderValue(s, loc, v, ShaderUniformDataType.Vec2);
    }

    static void Set4(Shader s, int loc, Vector4 v)
    {
        if (loc >= 0) Raylib.SetShaderValue(s, loc, v, ShaderUniformDataType.Vec4);
    }

    static void SetF(Shader s, int loc, float v)
    {
        if (loc >= 0) Raylib.SetShaderValue(s, loc, v, ShaderUniformDataType.Float);
    }

    public void Dispose()
    {
        foreach (var p in _programs)
            if (p is { Valid: true }) Raylib.UnloadShader(p.Shader);
        if (_outline.Valid) Raylib.UnloadShader(_outline.Shader);
        if (_shadow is { Valid: true }) Raylib.UnloadShader(_shadow.Shader);
        if (_shadowInstanced is { Valid: true }) Raylib.UnloadShader(_shadowInstanced.Shader);
        _shadow = _shadowInstanced = null;
        Array.Clear(_programs);
        _outline.Valid = false;
    }
}
