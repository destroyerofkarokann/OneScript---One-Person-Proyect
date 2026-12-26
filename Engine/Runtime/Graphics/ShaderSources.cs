namespace OneScript.Graphics;

static class ShaderSources
{
    public const string StandardVertex = @"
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

    public const string InstancedVertex = @"
in vec3 vertexPosition;
in vec2 vertexTexCoord;
in vec3 vertexNormal;
in vec4 vertexColor;
layout(location = 10) in mat4 instanceTransform;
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
uniform vec2 uvScale;
uniform int lightCount;
uniform vec4 lightPosition[8];
uniform vec4 lightDirection[8];
uniform vec4 lightColor[8];
out vec4 finalColor;
vec3 localLight(vec3 n, float bands)
{
    vec3 sum = vec3(0.0);
    for (int i = 0; i < lightCount; i++)
    {
        vec3 l = -lightDirection[i].xyz;
        float amount = 1.0;
        if (lightPosition[i].w < 1.5)
        {
            vec3 d = lightPosition[i].xyz - fragPosition;
            float dist = length(d);
            l = d / max(dist, 0.0001);
            amount = clamp(1.0 - dist / lightColor[i].a, 0.0, 1.0);
            amount *= amount;
            if (lightPosition[i].w > 0.5)
                amount *= smoothstep(lightDirection[i].w, mix(lightDirection[i].w, 1.0, 0.25), dot(-l, lightDirection[i].xyz));
        }
        float nd = dot(n, l);
        float shade = bands > 0.0 ? 0.55 * smoothstep(-bands, bands, nd) + 0.45 * smoothstep(0.45 - bands, 0.45 + bands, nd) : max(nd, 0.0);
        sum += lightColor[i].rgb * amount * shade;
    }
    return sum;
}
vec3 applyFog(vec3 color)
{
    float dist = length(viewPosition - fragPosition);
    float fog = clamp(1.0 - exp(-fogDensity * dist), 0.0, 1.0);
    return mix(color, fogColor, fog);
}";

    const string SurfaceInputs = FragmentInputs + @"
uniform sampler2D texture2;
uniform sampler2D shadowMap;
uniform mat4 lightMatrix;
uniform vec4 shadowParams;
uniform float receiveShadow;
uniform float normalStrength;
vec3 surfaceNormal(vec2 uv)
{
    vec3 n = normalize(fragNormal);
    if (normalStrength <= 0.0) return n;
    vec3 dp1 = dFdx(fragPosition);
    vec3 dp2 = dFdy(fragPosition);
    vec2 duv1 = dFdx(uv);
    vec2 duv2 = dFdy(uv);
    vec3 perp2 = cross(dp2, n);
    vec3 perp1 = cross(n, dp1);
    vec3 t = perp2 * duv1.x + perp1 * duv2.x;
    vec3 b = perp2 * duv1.y + perp1 * duv2.y;
    float size = max(dot(t, t), dot(b, b));
    if (size <= 0.0) return n;
    vec3 s = texture(texture2, uv).xyz * 2.0 - 1.0;
    s.xy *= normalStrength;
    return normalize((t * s.x - b * s.y) * inversesqrt(size) + n * s.z);
}
float sunVisibility(vec3 n)
{
    float strength = shadowParams.y * receiveShadow;
    if (strength <= 0.0) return 1.0;
    float slope = 1.0 - clamp(dot(n, -sunDirection), 0.0, 1.0);
    vec4 projected = lightMatrix * vec4(fragPosition + n * shadowParams.w * (1.0 + slope * 2.0), 1.0);
    vec3 uv = projected.xyz * 0.5 + 0.5;
    vec2 border = abs(uv.xy - 0.5);
    float fade = 1.0 - smoothstep(0.42, 0.49, max(border.x, border.y));
    if (fade <= 0.0 || uv.z >= 1.0) return 1.0;
    float lit = 0.0;
    for (int y = -1; y <= 1; y++)
    for (int x = -1; x <= 1; x++)
        lit += step(uv.z - shadowParams.z, texture(shadowMap, uv.xy + vec2(float(x), float(y)) * shadowParams.x).r);
    return mix(1.0, lit / 9.0, strength * fade);
}";

    public const string LitFragment = SurfaceInputs + @"
void main()
{
    vec2 uv = fragTexCoord * uvScale;
    vec4 base = texture(texture0, uv) * colDiffuse * fragColor;
    vec3 n = surfaceNormal(uv);
    float diffuse = max(dot(n, -sunDirection), 0.0) * sunVisibility(normalize(fragNormal));
    vec3 color = base.rgb * (ambientColor + sunColor * diffuse + localLight(n, 0.0));
    finalColor = vec4(applyFog(color), base.a);
}";

    public const string CelFragment = SurfaceInputs + @"
uniform float celSoftness;
uniform vec4 rimColor;
uniform float rimPower;
uniform vec4 shadowTint;
void main()
{
    vec2 uv = fragTexCoord * uvScale;
    vec4 base = texture(texture0, uv) * colDiffuse * fragColor;
    vec3 n = surfaceNormal(uv);
    float nd = dot(n, -sunDirection);
    float visible = smoothstep(0.3, 0.7, sunVisibility(normalize(fragNormal)));
    float half1 = smoothstep(-celSoftness, celSoftness, nd) * visible;
    float full = smoothstep(0.45 - celSoftness, 0.45 + celSoftness, nd) * visible;
    vec3 dark = mix(shadowColor, shadowTint.rgb, shadowTint.a);
    vec3 light = mix(dark, mix(dark, sunColor, 0.62), half1);
    light = mix(light, sunColor, full) + ambientColor * 0.2 + localLight(n, celSoftness);
    vec3 v = normalize(viewPosition - fragPosition);
    float rim = pow(1.0 - max(dot(n, v), 0.0), rimPower) * rimColor.a;
    vec3 color = base.rgb * light + rimColor.rgb * rim * mix(0.35, 1.0, half1);
    finalColor = vec4(applyFog(color), base.a);
}";

    public const string UnlitFragment = FragmentInputs + @"
void main()
{
    vec4 base = texture(texture0, fragTexCoord * uvScale) * colDiffuse * fragColor;
    finalColor = vec4(applyFog(base.rgb), base.a);
}";

    public const string WaterVertex = @"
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
out float fragCrest;
void main()
{
    vec4 world = matModel * vec4(vertexPosition, 1.0);
    float a = waveParams.x * 0.4;
    float f = waveParams.y;
    float s = waveParams.z;
    float p1 = world.x * f + time * s;
    float p2 = world.z * f * 0.8 + time * s * 1.3;
    float p3 = (world.x * 0.7 + world.z) * f * 1.7 - time * s * 0.7;
    float height = sin(p1) + cos(p2) + sin(p3) * 0.5;
    world.y += height * a;
    float dx = (cos(p1) + cos(p3) * 0.595) * a * f;
    float dz = (-sin(p2) * 0.8 + cos(p3) * 0.85) * a * f;
    fragNormal = normalize(vec3(-dx, 1.0, -dz));
    fragCrest = waveParams.x > 0.0 ? height / 2.5 : 0.0;
    fragPosition = world.xyz;
    fragTexCoord = vertexTexCoord;
    fragColor = vertexColor;
    gl_Position = matProjection * matView * world;
}";

    public const string WaterFragment = FragmentInputs + @"
in float fragCrest;
uniform vec4 waveParams;
uniform sampler2D sceneDepth;
uniform vec4 depthParams;
uniform vec2 resolution;
uniform vec4 waterDeep;
uniform vec4 waterFoam;
float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }
float noise(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), f.x), mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), f.x), f.y);
}
float linearDepth(float d)
{
    float n = depthParams.y;
    float f = depthParams.z;
    return 2.0 * n * f / (f + n - (d * 2.0 - 1.0) * (f - n));
}
void main()
{
    float drift = time * waveParams.w;
    vec2 flow = vec2(drift, drift * 0.6);
    vec4 base = texture(texture0, fragTexCoord * uvScale + flow) * colDiffuse * fragColor;
    vec3 n = normalize(fragNormal);
    vec3 v = normalize(viewPosition - fragPosition);
    float deep = 0.5;
    float edge = 0.0;
    if (depthParams.x > 0.5)
    {
        float column = max(linearDepth(texture(sceneDepth, gl_FragCoord.xy / resolution).r) - linearDepth(gl_FragCoord.z), 0.0) * max(abs(v.y), 0.12);
        deep = 1.0 - exp(-column / max(waterDeep.a, 0.01));
        edge = 1.0 - clamp(column / max(depthParams.w, 0.001), 0.0, 1.0);
    }
    float pattern = noise(fragPosition.xz * 1.6 + flow * 8.0) * 0.6 + noise(fragPosition.xz * 3.7 - flow * 11.0) * 0.4;
    float ring = 0.5 + 0.5 * sin(edge * 12.0 - time * 1.6 + pattern * 3.0);
    float shore = smoothstep(0.45, 0.6, edge * (0.62 + 0.5 * ring) + (pattern - 0.5) * 0.35);
    float crest = smoothstep(0.5, 0.95, fragCrest) * smoothstep(0.5, 0.62, pattern);
    float foam = clamp(max(shore, crest), 0.0, 1.0) * waterFoam.a;
    float diffuse = max(dot(n, -sunDirection), 0.0);
    float fresnel = pow(1.0 - max(dot(n, v), 0.0), 3.0);
    float spec = pow(max(dot(n, normalize(v - sunDirection)), 0.0), 96.0);
    vec3 light = ambientColor + sunColor * diffuse * 0.8 + localLight(n, 0.0);
    vec3 body = mix(base.rgb, waterDeep.rgb, deep) * light;
    body += smoothstep(0.62, 0.72, pattern) * 0.05 * light;
    body = mix(body, fogColor, fresnel * 0.35) + sunColor * smoothstep(0.35, 0.6, spec) * 0.5;
    vec3 color = mix(body, waterFoam.rgb * min(light, vec3(1.0)), foam);
    float alpha = clamp(mix(base.a * 0.7, max(base.a, 0.94), deep) + fresnel * 0.3 + foam, 0.0, 1.0);
    finalColor = vec4(applyFog(color), alpha);
}";

    public const string OutlineVertex = @"
in vec3 vertexPosition;
in vec3 vertexNormal;
uniform mat4 mvp;
uniform mat4 matModel;
uniform float outlineWidth;
out vec3 fragPosition;
void main()
{
    vec3 scale = max(vec3(length(matModel[0].xyz), length(matModel[1].xyz), length(matModel[2].xyz)), vec3(0.0001));
    vec3 n = length(vertexNormal) > 0.0001 ? normalize(vertexNormal) : vec3(0.0);
    vec3 p = vertexPosition + n * outlineWidth / scale;
    fragPosition = vec3(matModel * vec4(p, 1.0));
    gl_Position = mvp * vec4(p, 1.0);
}";

    public const string OutlineFragment = @"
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

    public const string ShadowVertex = @"
in vec3 vertexPosition;
uniform mat4 mvp;
void main()
{
    gl_Position = mvp * vec4(vertexPosition, 1.0);
}";

    public const string ShadowInstancedVertex = @"
in vec3 vertexPosition;
layout(location = 10) in mat4 instanceTransform;
uniform mat4 mvp;
void main()
{
    gl_Position = mvp * instanceTransform * vec4(vertexPosition, 1.0);
}";

    public const string ShadowFragment = @"
out vec4 finalColor;
void main()
{
    finalColor = vec4(1.0);
}";

    public const string SkyFragment = @"
uniform vec2 resolution;
uniform vec3 camForward;
uniform vec3 camRight;
uniform vec3 camUp;
uniform vec3 zenithColor;
uniform vec3 horizonColor;
uniform vec3 groundColor;
uniform vec3 sunColor;
uniform vec3 sunDirection;
uniform vec4 skyParams;
out vec4 finalColor;
float hash(vec3 p) { return fract(sin(dot(p, vec3(127.1, 311.7, 74.7))) * 43758.5453); }
void main()
{
    vec2 p = gl_FragCoord.xy / resolution * 2.0 - 1.0;
    vec3 d = normalize(camForward + camRight * p.x + camUp * p.y);
    float h = d.y;
    vec3 color = h >= 0.0 ? mix(horizonColor, zenithColor, pow(h, 0.55)) : mix(horizonColor, groundColor, smoothstep(0.0, 0.3, -h));
    float above = smoothstep(-0.02, 0.02, h);
    if (skyParams.z > 0.0 && h > 0.0)
    {
        vec3 cell = d * 110.0;
        vec3 id = floor(cell);
        float seed = hash(id);
        float star = step(0.993, seed) * (1.0 - smoothstep(0.05, 0.42, length(fract(cell) - 0.5)));
        float twinkle = 0.7 + 0.3 * sin(skyParams.w * 2.0 + seed * 4000.0);
        color += star * twinkle * skyParams.z * smoothstep(0.02, 0.3, h);
    }
    float s = max(dot(d, -sunDirection), 0.0);
    color += sunColor * (pow(s, 6.0) * 0.12 + pow(s, 48.0) * 0.28) * skyParams.y * above;
    if (skyParams.x < 1.0)
    {
        float disc = smoothstep(skyParams.x, mix(skyParams.x, 1.0, 0.25), s) * above;
        color = mix(color, min(sunColor * 1.25 + 0.35, vec3(2.0)), disc);
    }
    finalColor = vec4(color, 1.0);
}";

    public const string DepthCopyFragment = @"
uniform vec2 resolution;
uniform sampler2D depthTexture;
out vec4 finalColor;
void main()
{
    finalColor = vec4(texture(depthTexture, gl_FragCoord.xy / resolution).r, 0.0, 0.0, 1.0);
}";

    public const string BrightFragment = @"
uniform vec2 resolution;
uniform sampler2D sourceTexture;
uniform float threshold;
out vec4 finalColor;
void main()
{
    vec3 color = min(texture(sourceTexture, gl_FragCoord.xy / resolution).rgb, vec3(8.0));
    float luma = dot(color, vec3(0.2126, 0.7152, 0.0722));
    float knee = threshold * 0.25 + 0.0001;
    float soft = clamp(luma - threshold + knee, 0.0, 2.0 * knee);
    float weight = max(soft * soft / (4.0 * knee), luma - threshold) / max(luma, 0.0001);
    finalColor = vec4(color * weight, 1.0);
}";

    public const string BlurFragment = @"
uniform vec2 resolution;
uniform sampler2D sourceTexture;
uniform vec2 direction;
out vec4 finalColor;
void main()
{
    vec2 uv = gl_FragCoord.xy / resolution;
    vec2 near = direction / resolution * 1.3846153846;
    vec2 far = direction / resolution * 3.2307692308;
    vec3 color = texture(sourceTexture, uv).rgb * 0.2270270270;
    color += (texture(sourceTexture, uv + near).rgb + texture(sourceTexture, uv - near).rgb) * 0.3162162162;
    color += (texture(sourceTexture, uv + far).rgb + texture(sourceTexture, uv - far).rgb) * 0.0702702703;
    finalColor = vec4(color, 1.0);
}";

    public const string CompositeFragment = @"
uniform vec2 resolution;
uniform sampler2D sourceTexture;
uniform sampler2D bloomTexture;
uniform sampler2D depthTexture;
uniform vec4 postParams;
out vec4 finalColor;
vec3 aces(vec3 x)
{
    return clamp((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14), 0.0, 1.0);
}
void main()
{
    vec2 uv = gl_FragCoord.xy / resolution;
    vec3 color = texture(sourceTexture, uv).rgb;
    if (postParams.x > 0.0) color += texture(bloomTexture, uv).rgb * postParams.x;
    if (postParams.y > 0.5) color = pow(aces(pow(max(color, 0.0), vec3(2.2)) * postParams.z), vec3(1.0 / 2.2));
    finalColor = vec4(clamp(color, 0.0, 1.0), 1.0);
    gl_FragDepth = texture(depthTexture, uv).r;
}";

    public const string FxaaFragment = @"
uniform vec2 resolution;
uniform sampler2D sourceTexture;
uniform sampler2D depthTexture;
out vec4 finalColor;
float luma(vec3 c) { return dot(c, vec3(0.299, 0.587, 0.114)); }
void main()
{
    vec2 uv = gl_FragCoord.xy / resolution;
    vec2 px = 1.0 / resolution;
    vec3 center = texture(sourceTexture, uv).rgb;
    float m = luma(center);
    float nw = luma(texture(sourceTexture, uv + vec2(-1.0, 1.0) * px).rgb);
    float ne = luma(texture(sourceTexture, uv + vec2(1.0, 1.0) * px).rgb);
    float sw = luma(texture(sourceTexture, uv + vec2(-1.0, -1.0) * px).rgb);
    float se = luma(texture(sourceTexture, uv + vec2(1.0, -1.0) * px).rgb);
    float low = min(m, min(min(nw, ne), min(sw, se)));
    float high = max(m, max(max(nw, ne), max(sw, se)));
    vec3 color = center;
    if (high - low > max(0.04, high * 0.1))
    {
        vec2 dir = vec2((sw + se) - (nw + ne), (nw + sw) - (ne + se));
        float reduce = max((nw + ne + sw + se) * 0.03125, 0.0078125);
        dir = clamp(dir / (min(abs(dir.x), abs(dir.y)) + reduce), vec2(-8.0), vec2(8.0)) * px;
        vec3 a = 0.5 * (texture(sourceTexture, uv - dir / 6.0).rgb + texture(sourceTexture, uv + dir / 6.0).rgb);
        vec3 b = a * 0.5 + 0.25 * (texture(sourceTexture, uv - dir * 0.5).rgb + texture(sourceTexture, uv + dir * 0.5).rgb);
        float lb = luma(b);
        color = lb < low || lb > high ? a : b;
    }
    finalColor = vec4(color, 1.0);
    gl_FragDepth = texture(depthTexture, uv).r;
}";
}
