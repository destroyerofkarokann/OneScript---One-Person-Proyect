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
}

public sealed class ShaderLibrary : IDisposable
{
    const string StandardVertex = @"
in vec3 vertexPosition;
in vec2 vertexTexCoord;
in vec3 vertexNormal;
in vec4 vertexColor;
uniform mat4 mvp;
uniform mat4 matModel;
uniform mat4 matNormal;
out vec3 fragPosition;
out vec2 fragTexCoord;
out vec3 fragNormal;
out vec4 fragColor;
void main()
{
    fragPosition = vec3(matModel * vec4(vertexPosition, 1.0));
    fragTexCoord = vertexTexCoord;
    fragNormal = normalize(vec3(matNormal * vec4(vertexNormal, 0.0)));
    fragColor = vertexColor;
    gl_Position = mvp * vec4(vertexPosition, 1.0);
}";

    const string FragmentInputs = @"
in vec3 fragPosition;
in vec2 fragTexCoord;
in vec3 fragNormal;
in vec4 fragColor;
uniform sampler2D texture0;
uniform vec4 colDiffuse;
uniform vec3 sunDirection;
uniform vec3 sunColor;
uniform vec3 ambientColor;
uniform vec3 shadowColor;
uniform vec3 viewPosition;
uniform vec3 fogColor;
uniform float fogDensity;
uniform float time;
uniform vec4 waveParams;
out vec4 finalColor;
vec3 applyFog(vec3 color)
{
    float dist = length(viewPosition - fragPosition);
    float fog = clamp(1.0 - exp(-fogDensity * dist), 0.0, 1.0);
    return mix(color, fogColor, fog);
}";

    const string LitFragment = FragmentInputs + @"
void main()
{
    vec4 base = texture(texture0, fragTexCoord) * colDiffuse * fragColor;
    vec3 n = normalize(fragNormal);
    float diffuse = max(dot(n, -sunDirection), 0.0);
    vec3 color = base.rgb * (ambientColor + sunColor * diffuse);
    finalColor = vec4(applyFog(color), base.a);
}";

    const string CelFragment = FragmentInputs + @"
void main()
{
    vec4 base = texture(texture0, fragTexCoord) * colDiffuse * fragColor;
    vec3 n = normalize(fragNormal);
    float nd = dot(n, -sunDirection);
    float band = nd > 0.45 ? 1.0 : (nd > 0.0 ? 0.62 : 0.0);
    vec3 light = mix(shadowColor, sunColor, band) + ambientColor * 0.2;
    finalColor = vec4(applyFog(base.rgb * light), base.a);
}";

    const string UnlitFragment = FragmentInputs + @"
void main()
{
    vec4 base = texture(texture0, fragTexCoord) * colDiffuse * fragColor;
    finalColor = vec4(applyFog(base.rgb), base.a);
}";

    const string WaterVertex = @"
in vec3 vertexPosition;
in vec2 vertexTexCoord;
in vec3 vertexNormal;
in vec4 vertexColor;
uniform mat4 matModel;
uniform mat4 matView;
uniform mat4 matProjection;
uniform float time;
uniform vec4 waveParams;
out vec3 fragPosition;
out vec2 fragTexCoord;
out vec3 fragNormal;
out vec4 fragColor;
void main()
{
    vec4 world = matModel * vec4(vertexPosition, 1.0);
    float a = waveParams.x;
    float f = waveParams.y;
    float s = waveParams.z;
    float p1 = world.x * f + time * s;
    float p2 = world.z * f * 0.8 + time * s * 1.3;
    world.y += (sin(p1) + cos(p2)) * a * 0.5;
    float dx = cos(p1) * a * 0.5 * f;
    float dz = -sin(p2) * a * 0.5 * f * 0.8;
    fragNormal = normalize(vec3(-dx, 1.0, -dz));
    fragPosition = world.xyz;
    fragTexCoord = vertexTexCoord;
    fragColor = vertexColor;
    gl_Position = matProjection * matView * world;
}";

    const string WaterFragment = FragmentInputs + @"
void main()
{
    float scroll = waveParams.w;
    vec2 uv = fragPosition.xz * 0.35 + vec2(time * scroll, time * scroll * 0.6);
    float ripple = sin(uv.x * 6.0 + sin(uv.y * 4.0)) * sin(uv.y * 5.0 + sin(uv.x * 3.0 + time));
    vec4 tex = texture(texture0, fragTexCoord + vec2(time * scroll, time * scroll * 0.6));
    vec4 base = tex * colDiffuse * fragColor;
    vec3 n = normalize(fragNormal);
    float diffuse = max(dot(n, -sunDirection), 0.0);
    vec3 v = normalize(viewPosition - fragPosition);
    float fresnel = pow(1.0 - max(dot(n, v), 0.0), 3.0);
    vec3 h = normalize(v - sunDirection);
    float spec = pow(max(dot(n, h), 0.0), 64.0);
    vec3 color = base.rgb * (ambientColor + sunColor * diffuse * 0.8) + ripple * 0.06 + sunColor * spec * 0.6 + fresnel * 0.25;
    float alpha = clamp(base.a + fresnel * 0.3, 0.0, 1.0);
    finalColor = vec4(applyFog(color), alpha);
}";

    const string InstancedVertex = @"
in vec3 vertexPosition;
in vec2 vertexTexCoord;
in vec3 vertexNormal;
in vec4 vertexColor;
in mat4 instanceTransform;
uniform mat4 mvp;
out vec3 fragPosition;
out vec2 fragTexCoord;
out vec3 fragNormal;
out vec4 fragColor;
void main()
{
    vec4 world = instanceTransform * vec4(vertexPosition, 1.0);
    fragPosition = world.xyz;
    fragTexCoord = vertexTexCoord;
    fragNormal = normalize(mat3(instanceTransform) * vertexNormal);
    fragColor = vertexColor;
    gl_Position = mvp * world;
}";

    const string OutlineVertex = @"
in vec3 vertexPosition;
in vec3 vertexNormal;
uniform mat4 mvp;
uniform mat4 matModel;
uniform float outlineWidth;
out vec3 fragPosition;
void main()
{
    vec3 n = length(vertexNormal) > 0.0001 ? normalize(vertexNormal) : vec3(0.0);
    vec3 p = vertexPosition + n * outlineWidth;
    fragPosition = vec3(matModel * vec4(p, 1.0));
    gl_Position = mvp * vec4(p, 1.0);
}";

    const string OutlineFragment = @"
in vec3 fragPosition;
uniform vec4 outlineColor;
uniform vec3 viewPosition;
uniform vec3 fogColor;
uniform float fogDensity;
out vec4 finalColor;
void main()
{
    float dist = length(viewPosition - fragPosition);
    float fog = clamp(1.0 - exp(-fogDensity * dist), 0.0, 1.0);
    finalColor = vec4(mix(outlineColor.rgb, fogColor, fog), outlineColor.a);
}";

    sealed class Program
    {
        public Shader Shader;
        public bool Valid;
        public int SunDirection, SunColor, Ambient, Shadow, View, FogColor, FogDensity, Time, Wave, OutlineWidth, OutlineColor;
    }

    const int InstancedLit = 4;
    const int InstancedCel = 5;

    readonly Program[] _programs = new Program[6];
    readonly Program _outline = new();
    Material _outlineMaterial;
    bool _initialized;

    public bool OutlineReady => _outline.Valid;
    public Material OutlineMaterial => _outlineMaterial;

    public static string Header => OperatingSystem.IsAndroid() || OperatingSystem.IsIOS()
        ? "#version 300 es\nprecision mediump float;\n"
        : "#version 330\n";

    public void Init()
    {
        if (_initialized) return;
        _initialized = true;
        _programs[(int)Shading.Lit] = Load("Lit", StandardVertex, LitFragment);
        _programs[(int)Shading.Cel] = Load("Cel", StandardVertex, CelFragment);
        _programs[(int)Shading.Unlit] = Load("Unlit", StandardVertex, UnlitFragment);
        _programs[(int)Shading.Water] = Load("Water", WaterVertex, WaterFragment);
        _programs[InstancedLit] = LoadInstanced("InstancedLit", LitFragment);
        _programs[InstancedCel] = LoadInstanced("InstancedCel", CelFragment);
        var outline = Load("Outline", OutlineVertex, OutlineFragment);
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
        return p;
    }

    static unsafe Program LoadInstanced(string name, string fs)
    {
        var p = Load(name, InstancedVertex, fs);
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
        }
        if (_outline.Valid)
        {
            Set(_outline.Shader, _outline.View, l.ViewPosition);
            Set(_outline.Shader, _outline.FogColor, l.FogColor);
            SetF(_outline.Shader, _outline.FogDensity, l.FogDensity);
        }
    }

    public void SetWave(Vector4 wave)
    {
        var p = _programs[(int)Shading.Water];
        if (p is { Valid: true } && p.Wave >= 0) Raylib.SetShaderValue(p.Shader, p.Wave, wave, ShaderUniformDataType.Vec4);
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

    static void SetF(Shader s, int loc, float v)
    {
        if (loc >= 0) Raylib.SetShaderValue(s, loc, v, ShaderUniformDataType.Float);
    }

    public void Dispose()
    {
        foreach (var p in _programs)
            if (p is { Valid: true }) Raylib.UnloadShader(p.Shader);
        if (_outline.Valid) Raylib.UnloadShader(_outline.Shader);
        Array.Clear(_programs);
        _outline.Valid = false;
    }
}
