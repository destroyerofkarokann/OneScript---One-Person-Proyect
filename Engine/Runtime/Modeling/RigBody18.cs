using System.Numerics;
using System.Text;
using OneScript.Core;
using OneScript.Meshes;
using OneScript.Procedural;
using Raylib_cs;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Scenes;

namespace OneScript.Modeling;

public enum RigPreset { Anime, Chibi, Heroic }

public enum RigColor { Skin, Hair, Shirt, Pants, Shoes, Eyes }

public static class Rig18
{
    public const int BoneCount = 18;
    public const int Pelvis = 0, Spine = 1, Chest = 2, Neck = 3, Head = 4, ShoulderL = 5, UpperArmL = 6, ForearmL = 7, HandL = 8,
        ShoulderR = 9, UpperArmR = 10, ForearmR = 11, HandR = 12, ThighL = 13, ShinL = 14, FootL = 15, ThighR = 16, ShinR = 17;
    public const string EndFootR = "Foot_R";

    public static readonly string[] Bones =
    {
        "Pelvis", "Spine", "Chest", "Neck", "Head", "Shoulder_L", "UpperArm_L", "Forearm_L", "Hand_L",
        "Shoulder_R", "UpperArm_R", "Forearm_R", "Hand_R", "Thigh_L", "Shin_L", "Foot_L", "Thigh_R", "Shin_R"
    };

    public static readonly int[] Parent = { -1, 0, 1, 2, 3, 2, 5, 6, 7, 2, 9, 10, 11, 0, 13, 14, 0, 16 };

    static readonly Dictionary<string, int> Aliases = BuildAliases();

    static Dictionary<string, int> BuildAliases()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Bones.Length; i++)
        {
            d[Bones[i]] = i;
            d[Bones[i].Replace("_", "")] = i;
        }
        foreach (var (name, bone) in new[]
        {
            ("Cadera", Pelvis), ("Hips", Pelvis), ("Torso", Spine), ("Body", Spine), ("Pecho", Chest), ("Cuello", Neck), ("Cabeza", Head),
            ("Brazo_Izq", UpperArmL), ("BrazoIzq", UpperArmL), ("Arm_L", UpperArmL), ("Left_Arm", UpperArmL), ("LeftArm", UpperArmL),
            ("Brazo_Der", UpperArmR), ("BrazoDer", UpperArmR), ("Arm_R", UpperArmR), ("Right_Arm", UpperArmR), ("RightArm", UpperArmR),
            ("Pierna_Izq", ThighL), ("PiernaIzq", ThighL), ("Leg_L", ThighL), ("Left_Leg", ThighL), ("LeftLeg", ThighL),
            ("Pierna_Der", ThighR), ("PiernaDer", ThighR), ("Leg_R", ThighR), ("Right_Leg", ThighR), ("RightLeg", ThighR),
            ("Mano_Izq", HandL), ("Mano_Der", HandR), ("Pie_Izq", FootL), ("Cabeza_Top", Head), ("Espalda", Chest)
        }) d[name] = bone;
        return d;
    }

    public static int IndexOf(string name) => Aliases.TryGetValue(name.Trim(), out int i) ? i : -1;

    public static int Require(string name)
    {
        int i = IndexOf(name);
        return i >= 0 ? i : throw new ArgumentException($"Hueso desconocido '{name}' (usa {string.Join(", ", Bones)})");
    }
}

public sealed record RigSpec
{
    public const string Prefix = "rig18:";

    public RigPreset Preset { get; init; } = RigPreset.Anime;
    public float Height { get; init; }
    public Color Skin { get; init; }
    public Color Hair { get; init; }
    public Color Shirt { get; init; }
    public Color Pants { get; init; }
    public Color Shoes { get; init; }
    public Color Eyes { get; init; }

    public static float DefaultHeight(RigPreset p) => p switch { RigPreset.Chibi => 1.1f, RigPreset.Heroic => 1.95f, _ => 1.7f };

    public static RigSpec For(RigPreset p)
    {
        var spec = new RigSpec
        {
            Preset = p, Height = DefaultHeight(p),
            Skin = new(244, 206, 176, 255), Hair = new(58, 42, 74, 255), Shirt = new(66, 120, 214, 255),
            Pants = new(52, 58, 78, 255), Shoes = new(120, 72, 44, 255), Eyes = new(40, 60, 110, 255)
        };
        return p switch
        {
            RigPreset.Chibi => spec with { Hair = new(232, 148, 58, 255), Shirt = new(222, 82, 92, 255), Eyes = new(70, 46, 34, 255) },
            RigPreset.Heroic => spec with { Hair = new(40, 32, 30, 255), Shirt = new(176, 44, 48, 255), Pants = new(44, 44, 52, 255), Skin = new(226, 178, 144, 255) },
            _ => spec
        };
    }

    public Color this[RigColor c] => c switch
    {
        RigColor.Skin => Skin, RigColor.Hair => Hair, RigColor.Shirt => Shirt, RigColor.Pants => Pants, RigColor.Shoes => Shoes, _ => Eyes
    };

    public static bool IsSpec(string text) => text.TrimStart().StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    public static RigPreset ParsePreset(string text) =>
        Enum.TryParse<RigPreset>(text, true, out var p) && Enum.IsDefined(p) ? p : throw JsonUtil.Bad("preset", "anime, chibi o heroic");

    public static RigSpec Parse(string text)
    {
        var t = new SpecText(text, Prefix);
        var d = For(ParsePreset(t.Head));
        Color C(string key, Color def) => t.Text(key) is { } v ? JsonUtil.ParseColor(v, key) : def;
        return (d with
        {
            Height = t.Num("height", d.Height), Skin = C("skin", d.Skin), Hair = C("hair", d.Hair), Shirt = C("shirt", d.Shirt),
            Pants = C("pants", d.Pants), Shoes = C("shoes", d.Shoes), Eyes = C("eyes", d.Eyes)
        }).Validated();
    }

    public RigSpec Validated() => Height is >= 0.2f and <= 20f ? this : throw JsonUtil.Bad("height", "un numero entre 0.2 y 20");

    public override string ToString()
    {
        var d = For(Preset);
        var sb = new StringBuilder(Prefix).Append(Preset.ToString().ToLowerInvariant());
        SpecText.Append(sb, "height", Height, d.Height);
        void C(string key, Color v, Color def)
        {
            if (!v.Equals(def)) SpecText.Append(sb, key, JsonUtil.ToHex(v));
        }
        C("skin", Skin, d.Skin);
        C("hair", Hair, d.Hair);
        C("shirt", Shirt, d.Shirt);
        C("pants", Pants, d.Pants);
        C("shoes", Shoes, d.Shoes);
        C("eyes", Eyes, d.Eyes);
        return sb.ToString();
    }
}

public sealed class RigSkeleton
{
    public readonly Vector3[] Bind = new Vector3[Rig18.BoneCount];
    public readonly Vector3[] Local = new Vector3[Rig18.BoneCount];
    public Vector3 FootR, PalmL, PalmR, HeadTop, Back;
    public float Height, Thigh, Shin, HeadRadius, LimbRadius;

    public readonly record struct Shape(float Head, float Hip, float Shoulder, float HipWidth, float Arm, float Limb, float Width, float Depth, float Hand, float Foot);

    public static Shape Of(RigPreset p) => p switch
    {
        RigPreset.Chibi => new(0.42f, 0.25f, 0.125f, 0.062f, 0.27f, 0.046f, 0.112f, 0.088f, 0.046f, 0.075f),
        RigPreset.Heroic => new(0.135f, 0.50f, 0.135f, 0.056f, 0.35f, 0.038f, 0.108f, 0.072f, 0.032f, 0.078f),
        _ => new(0.175f, 0.485f, 0.098f, 0.046f, 0.335f, 0.027f, 0.080f, 0.056f, 0.026f, 0.070f)
    };

    public RigSkeleton(RigPreset preset, float height)
    {
        var s = Of(preset);
        Height = height;
        float neck = 1f - s.Head - (preset == RigPreset.Chibi ? 0.01f : 0.035f), hip = s.Hip, knee = hip * 0.54f, ankle = hip * 0.11f;
        float tilt = 12f * MathUtil.Deg2Rad;
        var down = new Vector3(MathF.Sin(tilt), -MathF.Cos(tilt), 0);
        Set(Rig18.Pelvis, new(0, hip, 0));
        Set(Rig18.Spine, new(0, float.Lerp(hip, neck, 0.25f), 0));
        Set(Rig18.Chest, new(0, float.Lerp(hip, neck, 0.56f), 0));
        Set(Rig18.Neck, new(0, neck, 0));
        Set(Rig18.Head, new(0, 1f - s.Head, 0));
        float armY = neck - s.Limb * 1.35f;
        for (int side = 0; side < 2; side++)
        {
            var m = new Vector3(side == 0 ? 1 : -1, 1, 1);
            int arm = side == 0 ? Rig18.ShoulderL : Rig18.ShoulderR, leg = side == 0 ? Rig18.ThighL : Rig18.ThighR;
            var shoulder = new Vector3(s.Shoulder, armY, 0);
            Set(arm, new Vector3(s.Shoulder * 0.35f, armY + s.Limb * 0.4f, 0) * m);
            Set(arm + 1, shoulder * m);
            Set(arm + 2, (shoulder + down * s.Arm * 0.47f) * m);
            Set(arm + 3, (shoulder + down * s.Arm * 0.88f) * m);
            Set(leg, new Vector3(s.HipWidth, hip, 0) * m);
            Set(leg + 1, new Vector3(s.HipWidth, knee, 0) * m);
            if (side == 0) Set(leg + 2, new Vector3(s.HipWidth, ankle, 0));
        }
        FootR = new Vector3(-s.HipWidth, ankle, 0) * height;
        for (int i = 0; i < Rig18.BoneCount; i++) Local[i] = Rig18.Parent[i] < 0 ? Bind[i] : Bind[i] - Bind[Rig18.Parent[i]];
        PalmL = down * s.Hand * 1.3f * height;
        PalmR = PalmL * new Vector3(-1, 1, 1);
        HeadTop = new Vector3(0, s.Head * height, 0);
        Back = new Vector3(0, 0, -s.Depth * 1.1f * height);
        Thigh = (hip - knee) * height;
        Shin = (knee - ankle) * height;
        HeadRadius = s.Head * 0.5f * height;
        LimbRadius = s.Limb * height;

        void Set(int bone, Vector3 p) => Bind[bone] = p * height;
    }

    public Vector3 AttachOffset(string name, int bone) => bone switch
    {
        Rig18.HandL => PalmL,
        Rig18.HandR => PalmR,
        Rig18.Head when name.Contains("top", StringComparison.OrdinalIgnoreCase) => HeadTop,
        Rig18.Chest when name.Equals("Espalda", StringComparison.OrdinalIgnoreCase) => Back,
        _ => Vector3.Zero
    };
}

public sealed class RigBody
{
    static readonly Dictionary<string, RigBody> Cache = new();

    public required RigSpec Spec { get; init; }
    public required RigSkeleton Skeleton { get; init; }
    public Vector3[] Positions = Array.Empty<Vector3>();
    public Vector3[] Normals = Array.Empty<Vector3>();
    public Color[] Colors = Array.Empty<Color>();
    public (byte A, byte B, float W)[] Weights = Array.Empty<(byte, byte, float)>();
    public ushort[] Indices = Array.Empty<ushort>();
    public float[] BoneRadius = new float[Rig18.BoneCount];

    public static RigBody Get(RigSpec spec)
    {
        string key = spec.ToString();
        if (Cache.TryGetValue(key, out var body)) return body;
        if (Cache.Count >= 32) Cache.Clear();
        return Cache[key] = new Builder(spec).Build();
    }

    public unsafe Raylib_cs.Mesh ToMesh()
    {
        int n = Positions.Length;
        var mesh = new Raylib_cs.Mesh { VertexCount = n, TriangleCount = Indices.Length / 3 };
        mesh.Vertices = (float*)Raylib.MemAlloc((uint)(n * 12));
        mesh.Normals = (float*)Raylib.MemAlloc((uint)(n * 12));
        mesh.TexCoords = (float*)Raylib.MemAlloc((uint)(n * 8));
        mesh.Colors = (byte*)Raylib.MemAlloc((uint)(n * 4));
        mesh.Indices = (ushort*)Raylib.MemAlloc((uint)(Indices.Length * 2));
        for (int i = 0; i < n; i++)
        {
            ((Vector3*)mesh.Vertices)[i] = Positions[i];
            ((Vector3*)mesh.Normals)[i] = Normals[i];
            ((Vector2*)mesh.TexCoords)[i] = Vector2.Zero;
            ((Color*)mesh.Colors)[i] = Colors[i];
        }
        for (int i = 0; i < Indices.Length; i++) mesh.Indices[i] = Indices[i];
        Raylib.UploadMesh(ref mesh, true);
        return mesh;
    }

    public unsafe void Skin(ReadOnlySpan<Matrix4x4> palette, Vector3* positions, Vector3* normals)
    {
        for (int i = 0; i < Positions.Length; i++)
        {
            var (a, b, w) = Weights[i];
            ref readonly var ma = ref palette[a];
            var p = Vector3.Transform(Positions[i], ma);
            var n = Vector3.TransformNormal(Normals[i], ma);
            if (w < 1f)
            {
                ref readonly var mb = ref palette[b];
                p = Vector3.Lerp(Vector3.Transform(Positions[i], mb), p, w);
                n = Vector3.Lerp(Vector3.TransformNormal(Normals[i], mb), n, w);
            }
            float len = n.LengthSquared();
            positions[i] = p;
            normals[i] = len > 1e-12f ? n / MathF.Sqrt(len) : Vector3.UnitY;
        }
    }

    public void Export(string path, string name)
    {
        var nodes = new NodeBuilder[Rig18.BoneCount];
        var root = new NodeBuilder(name);
        for (int i = 0; i < nodes.Length; i++)
        {
            nodes[i] = (Rig18.Parent[i] < 0 ? root : nodes[Rig18.Parent[i]]).CreateNode(Rig18.Bones[i]);
            nodes[i].LocalTransform = Matrix4x4.CreateTranslation(Skeleton.Local[i]);
        }
        nodes[Rig18.ShinR].CreateNode(Rig18.EndFootR).LocalTransform = Matrix4x4.CreateTranslation(Skeleton.FootR - Skeleton.Bind[Rig18.ShinR]);

        var mesh = new MeshBuilder<VertexPositionNormal, VertexColor1, VertexJoints4>(name);
        var prim = mesh.UsePrimitive(GltfExporter.Matte(name + "_mat"));
        VertexBuilder<VertexPositionNormal, VertexColor1, VertexJoints4> V(int i)
        {
            var c = Colors[i];
            var (a, b, w) = Weights[i];
            return new(new VertexPositionNormal(Positions[i], Normals[i]), new VertexColor1(new Vector4(c.R, c.G, c.B, c.A) / 255f),
                w >= 1f ? new VertexJoints4(a) : new VertexJoints4((a, w), (b, 1f - w)));
        }
        for (int i = 0; i < Indices.Length; i += 3) prim.AddTriangle(V(Indices[i]), V(Indices[i + 1]), V(Indices[i + 2]));

        var pose = new Pose18();
        foreach (var clip in Enum.GetValues<RigClip>())
        {
            string track = clip.ToString();
            float duration = RigClips.Duration(clip, Skeleton);
            const int frames = 24;
            for (int k = 0; k <= frames; k++)
            {
                float u = k / (float)frames, t = u * duration;
                RigClips.Sample(clip, u, 1f, Skeleton, pose);
                for (int b = 0; b < nodes.Length; b++) nodes[b].UseRotation(track).SetPoint(t, pose.Rotation[b]);
                nodes[Rig18.Pelvis].UseTranslation(track).SetPoint(t, Skeleton.Local[Rig18.Pelvis] + pose.Root);
            }
        }

        var scene = new SceneBuilder(name);
        scene.AddSkinnedMesh(mesh, Matrix4x4.Identity, nodes);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp.glb";
        scene.ToGltf2().SaveGLB(tmp);
        File.Move(tmp, path, true);
    }

    public MeshData ToMeshData()
    {
        var data = new MeshData();
        foreach (int i in Indices) data.Add(Positions[i], Normals[i], Colors[i]);
        return data;
    }

    sealed class Builder
    {
        readonly record struct Ring(Vector3 C, Vector3 X, Vector3 Z);

        static readonly Vector3 Plain = new(1, 0, 1);

        readonly RigSpec _spec;
        readonly RigSkeleton _k;
        readonly RigSkeleton.Shape _s;
        readonly float _h;
        readonly List<Vector3> _p = new(), _n = new();
        readonly List<Color> _c = new();
        readonly List<(byte, byte, float)> _w = new();
        readonly List<ushort> _i = new();

        public Builder(RigSpec spec)
        {
            _spec = spec;
            _h = spec.Height;
            _k = new RigSkeleton(spec.Preset, _h);
            _s = RigSkeleton.Of(spec.Preset);
        }

        static Color Shade(Color c, float f) => new((byte)Math.Clamp(c.R * f, 0, 255), (byte)Math.Clamp(c.G * f, 0, 255), (byte)Math.Clamp(c.B * f, 0, 255), c.A);

        void Loft(IReadOnlyList<Ring> rings, Func<int, Color> color, Func<Vector3, (byte, byte, float)> weight, int sides = 14)
        {
            int count = rings.Count;
            var pos = new Vector3[count, sides];
            for (int r = 0; r < count; r++)
                for (int s = 0; s < sides; s++)
                {
                    float a = MathF.Tau * s / sides;
                    pos[r, s] = rings[r].C + rings[r].X * MathF.Cos(a) + rings[r].Z * MathF.Sin(a);
                }
            var normal = new Vector3[count, sides];
            bool pole0 = rings[0].X.LengthSquared() < 1e-12f, pole1 = rings[^1].X.LengthSquared() < 1e-12f;
            for (int r = 0; r + 1 < count; r++)
                for (int s = 0; s < sides; s++)
                {
                    int e = (s + 1) % sides;
                    var n = Vector3.Cross(pos[r + 1, e] - pos[r, s], pos[r, e] - pos[r + 1, s]);
                    normal[r, s] += n;
                    normal[r, e] += n;
                    normal[r + 1, s] += n;
                    normal[r + 1, e] += n;
                }
            foreach (var (pole, r) in new[] { (pole0, 0), (pole1, count - 1) })
            {
                if (!pole) continue;
                var sum = Vector3.Zero;
                for (int s = 0; s < sides; s++) sum += normal[r, s];
                for (int s = 0; s < sides; s++) normal[r, s] = sum;
            }
            float volume = 0;
            for (int r = 0; r + 1 < count; r++)
                for (int s = 0; s < sides; s++) volume += Vector3.Dot(pos[r, s] - rings[r].C, normal[r, s]);
            bool flip = volume < 0;

            var id = new int[count, sides];
            for (int r = 0; r + 1 < count; r++)
            {
                var c = color(r);
                if (r == 0 || !color(r - 1).Equals(c)) AddRing(r, c);
                AddRing(r + 1, c, true);
                for (int s = 0; s < sides; s++)
                {
                    int e = (s + 1) % sides;
                    int a = id[r, s], b = id[r, e], d = _next[s], f = _next[e];
                    if (!(r == 0 && pole0)) Tri(a, d, b, flip);
                    if (!(r + 2 == count && pole1)) Tri(b, d, f, flip);
                }
                for (int s = 0; s < sides; s++) id[r + 1, s] = _next[s];
            }

            void AddRing(int r, Color c, bool next = false)
            {
                for (int s = 0; s < sides; s++)
                {
                    int v = _p.Count;
                    var n = normal[r, s];
                    n = n.LengthSquared() > 1e-20f ? Vector3.Normalize(n) : Vector3.UnitY;
                    _p.Add(pos[r, s]);
                    _n.Add(flip ? -n : n);
                    _c.Add(c);
                    _w.Add(weight(pos[r, s]));
                    if (next) _next[s] = v;
                    else id[r, s] = v;
                }
            }
        }

        readonly int[] _next = new int[64];

        void Tri(int a, int b, int c, bool flip)
        {
            _i.Add((ushort)a);
            _i.Add((ushort)(flip ? c : b));
            _i.Add((ushort)(flip ? b : c));
        }

        static Func<Vector3, (byte, byte, float)> Rigid(int bone) => _ => ((byte)bone, (byte)bone, 1f);

        void Limb(int bone, Vector3 a, Vector3 b, float ra, float rb, Color first, Color second, float split, float bulge = 0f, float cuff = 0f)
        {
            var axis = Vector3.Normalize(b - a);
            var x = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX));
            var z = Vector3.Cross(x, axis);
            var rings = new List<Ring>();
            var bands = new List<Color>();
            const int cap = 4;
            void Add(Vector3 c, float r, Color band)
            {
                rings.Add(new Ring(c, x * r, z * r));
                bands.Add(band);
            }
            for (int i = 0; i < cap; i++)
            {
                float t = MathF.PI / 2 * i / cap;
                Add(a - axis * MathF.Cos(t) * ra, MathF.Sin(t) * ra, first);
            }
            const int spans = 6;
            for (int i = 0; i <= spans; i++)
            {
                float t = i / (float)spans;
                float r = float.Lerp(ra, rb, t) * (1f + bulge * MathF.Sin(MathF.PI * MathF.Min(1f, t * 1.4f)));
                if (split > 0 && split < 1 && i > 0)
                {
                    float before = (i - 1) / (float)spans;
                    if (split > before && split <= t)
                    {
                        float rs = float.Lerp(ra, rb, split) * (1f + bulge * MathF.Sin(MathF.PI * MathF.Min(1f, split * 1.4f)));
                        var at = Vector3.Lerp(a, b, split);
                        Add(at, rs * (1f + cuff), first);
                        Add(at + axis * rs * 0.02f, rs, second);
                        if (split == t) continue;
                    }
                }
                Add(Vector3.Lerp(a, b, t), r * (t < split ? 1f + cuff : 1f), t < split ? first : second);
            }
            for (int i = 1; i <= cap; i++)
            {
                float t = MathF.PI / 2 * i / cap;
                Add(b + axis * MathF.Sin(t) * rb, i == cap ? 0 : MathF.Cos(t) * rb, second);
            }
            Loft(rings, i => bands[i], Rigid(bone));
        }

        void Blob(Vector3 center, Vector3 x, Vector3 y, Vector3 z, Color color, Func<Vector3, (byte, byte, float)> weight, int rings = 8, int sides = 14, Func<float, Vector3, Vector3>? warp = null)
        {
            var list = new List<Ring>();
            for (int i = 0; i <= rings; i++)
            {
                float a = MathF.PI * i / rings, r = i == 0 || i == rings ? 0 : MathF.Sin(a), t = -MathF.Cos(a);
                var scale = warp?.Invoke(t, Plain) ?? Plain;
                list.Add(new Ring(center + y * t + z * scale.Y, x * (r * scale.X), z * (r * scale.Z)));
            }
            Loft(list, _ => color, weight, sides);
        }

        void Spike(Vector3 from, Vector3 to, float width, float depth, Vector3 facing, Color color)
        {
            var axis = Vector3.Normalize(to - from);
            var x = Vector3.Normalize(Vector3.Cross(axis, facing));
            var z = Vector3.Cross(x, axis);
            var rings = new List<Ring>();
            const int n = 6;
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n, r = i == n || i == 0 ? 0 : MathF.Pow(1 - t, 0.75f) * MathF.Min(1f, 0.55f + t * 3f);
                rings.Add(new Ring(Vector3.Lerp(from, to, t) + z * (MathF.Sin(t * MathF.PI) * depth * 0.3f), x * (r * width), z * (r * depth)));
            }
            Loft(rings, _ => color, Rigid(Rig18.Head), 8);
        }

        public RigBody Build()
        {
            var b = _k.Bind;
            float h = _h, limb = _s.Limb * h, w = _s.Width * h, d = _s.Depth * h;
            Torso(limb, w, d);
            for (int side = 0; side < 2; side++)
            {
                int arm = side == 0 ? Rig18.ShoulderL : Rig18.ShoulderR, leg = side == 0 ? Rig18.ThighL : Rig18.ThighR;
                float sign = side == 0 ? 1f : -1f;
                Limb(arm, b[arm], b[arm + 1], limb * 1.15f, limb * 1.15f, _spec.Shirt, _spec.Shirt, 1f);
                Limb(arm + 1, b[arm + 1], b[arm + 2], limb * 1.18f, limb * 0.88f, _spec.Shirt, _spec.Skin, 0.55f, 0.05f, 0.1f);
                Limb(arm + 2, b[arm + 2], b[arm + 3], limb * 0.88f, limb * 0.68f, _spec.Skin, _spec.Skin, 1f, 0.12f);
                Hand(arm + 3, b[arm + 3], sign);
                float thigh = MathF.Min(limb * 1.62f, _s.HipWidth * h * 1.02f), calf = thigh * 0.76f;
                Limb(leg, b[leg], b[leg + 1], thigh, calf, _spec.Pants, _spec.Pants, 1f, 0.02f);
                var ankle = side == 0 ? b[Rig18.FootL] : _k.FootR;
                Limb(leg + 1, b[leg + 1], ankle, calf, thigh * 0.56f, _spec.Pants, _spec.Shoes, 0.55f, 0.08f, 0.1f);
                Foot(side == 0 ? Rig18.FootL : Rig18.ShinR, ankle, thigh * 0.62f);
            }
            Limb(Rig18.Neck, b[Rig18.Neck] - Vector3.UnitY * limb * 0.4f, b[Rig18.Head] + Vector3.UnitY * _k.HeadRadius * 0.3f, limb * 0.98f, limb * 0.9f, _spec.Skin, _spec.Skin, 1f);
            HeadParts();

            var body = new RigBody
            {
                Spec = _spec, Skeleton = _k, Positions = _p.ToArray(), Normals = _n.ToArray(), Colors = _c.ToArray(), Weights = _w.ToArray(), Indices = _i.ToArray()
            };
            for (int i = 0; i < _p.Count; i++)
            {
                int bone = _w[i].Item1;
                body.BoneRadius[bone] = MathF.Max(body.BoneRadius[bone], Vector3.Distance(_p[i], _k.Bind[bone]));
                bone = _w[i].Item2;
                body.BoneRadius[bone] = MathF.Max(body.BoneRadius[bone], Vector3.Distance(_p[i], _k.Bind[bone]));
            }
            return body;
        }

        void Torso(float limb, float w, float d)
        {
            var b = _k.Bind;
            float hip = b[Rig18.Pelvis].Y, spine = b[Rig18.Spine].Y, chest = b[Rig18.Chest].Y, neck = b[Rig18.Neck].Y;
            float thigh = MathF.Min(limb * 1.62f, _s.HipWidth * _h * 1.02f), hips = _s.HipWidth * _h + thigh;
            bool chibi = _spec.Preset == RigPreset.Chibi;
            float waist = w * (_spec.Preset == RigPreset.Heroic ? 0.78f : chibi ? 0.95f : 0.74f);
            var rows = new (float Y, float X, float Z, Color Band)[]
            {
                (hip - thigh * 1.0f, 0, 0, _spec.Pants),
                (hip - thigh * 0.85f, hips * 0.5f, thigh * 0.62f, _spec.Pants),
                (hip - thigh * 0.45f, hips * 0.88f, thigh * 0.95f, _spec.Pants),
                (hip, hips, thigh * 1.06f, _spec.Pants),
                (float.Lerp(hip, spine, 0.55f), float.Lerp(hips, waist, 0.45f), MathF.Max(thigh, d * 0.86f), _spec.Pants),
                (float.Lerp(hip, spine, 0.8f), float.Lerp(hips, waist, 0.7f) * 1.05f, d * 0.92f, Shade(_spec.Shoes, 0.7f)),
                (spine, waist * 1.05f, d * 0.88f, Shade(_spec.Shoes, 0.7f)),
                (spine + (chest - spine) * 0.12f, waist * 1.02f, d * 0.86f, _spec.Shirt),
                (float.Lerp(spine, chest, 0.5f), float.Lerp(waist, w, 0.45f), d * 0.9f, _spec.Shirt),
                (chest, w, d, _spec.Shirt),
                (float.Lerp(chest, neck, 0.45f), w * 1.06f, d * 1.02f, _spec.Shirt),
                (float.Lerp(chest, neck, 0.75f), w * 0.95f, d * 0.85f, _spec.Shirt),
                (float.Lerp(chest, neck, 0.95f), w * 0.62f, d * 0.66f, _spec.Shirt),
                (neck + limb * 0.15f, limb * 1.15f, limb * 1.1f, _spec.Shirt),
                (neck + limb * 0.2f, 0, 0, _spec.Shirt)
            };
            var rings = Array.ConvertAll(rows, r => new Ring(new Vector3(0, r.Y, 0), Vector3.UnitX * r.X, Vector3.UnitZ * r.Z));
            Loft(rings, i => rows[i].Band, p =>
            {
                if (p.Y <= hip) return ((byte)Rig18.Pelvis, (byte)Rig18.Pelvis, 1f);
                float half = (chest - spine) * 0.5f, low = float.Lerp(hip, spine, 0.35f);
                if (p.Y < low) return ((byte)Rig18.Pelvis, (byte)Rig18.Pelvis, 1f);
                if (p.Y < spine + half * 0.5f) return ((byte)Rig18.Spine, (byte)Rig18.Pelvis, Smooth((p.Y - low) / (spine + half * 0.5f - low)));
                if (p.Y < chest + half) return ((byte)Rig18.Chest, (byte)Rig18.Spine, Smooth((p.Y - spine - half * 0.5f) / (chest + half * 0.5f - spine)));
                return ((byte)Rig18.Chest, (byte)Rig18.Chest, 1f);
            }, 18);
        }

        static float Smooth(float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        void Hand(int bone, Vector3 wrist, float sign)
        {
            float r = _s.Hand * _h;
            var palm = sign > 0 ? _k.PalmL : _k.PalmR;
            var down = Vector3.Normalize(palm);
            var side = Vector3.Normalize(Vector3.Cross(down, Vector3.UnitZ));
            Blob(wrist + down * r * 1.15f, side * r * 0.62f, down * r * 1.45f, Vector3.Cross(side, down) * r * 0.95f, _spec.Skin, Rigid(bone), 8, 12);
            Limb(bone, wrist + down * r * 0.7f + Vector3.UnitZ * r * 0.6f, wrist + down * r * 1.7f + Vector3.UnitZ * r * 1.15f, r * 0.34f, r * 0.26f, _spec.Skin, _spec.Skin, 1f);
        }

        void Foot(int bone, Vector3 ankle, float r)
        {
            float length = _s.Foot * _h, height = ankle.Y;
            var rows = new (float Z, float Y, float X)[]
            {
                (-0.62f, 0.35f, 0f), (-0.58f, 0.62f, 0.55f), (-0.42f, 0.95f, 0.86f), (-0.1f, 1.15f, 0.98f), (0.35f, 0.92f, 1.1f),
                (0.8f, 0.66f, 1.16f), (1.15f, 0.52f, 0.98f), (1.32f, 0.38f, 0.6f), (1.38f, 0.24f, 0f)
            };
            const int sides = 14;
            var rings = new List<Ring>();
            foreach (var q in rows)
            {
                float top = MathF.Max(height, r * 0.95f) * q.Y;
                rings.Add(new Ring(new Vector3(ankle.X, top * 0.5f, ankle.Z + q.Z * length), Vector3.UnitX * (q.X * r), Vector3.UnitY * (q.X > 0 ? top * 0.5f : 0)));
            }
            int start = _p.Count;
            Loft(rings, _ => _spec.Shoes, Rigid(bone), sides);
            var sole = Shade(_spec.Shoes, 0.55f);
            for (int i = start; i < _p.Count; i++)
                if (_n[i].Y < -0.35f) _c[i] = sole;
        }

        void HeadParts()
        {
            float r = _k.HeadRadius;
            bool chibi = _spec.Preset == RigPreset.Chibi, hero = _spec.Preset == RigPreset.Heroic;
            var c = _k.Bind[Rig18.Head] + Vector3.UnitY * r;
            float rx = r * (chibi ? 0.98f : 0.8f), rz = r * (chibi ? 0.9f : 0.86f);
            float jaw = chibi ? 0.12f : hero ? 0.26f : 0.42f;
            Vector3 Warp(float t, Vector3 _) => t < 0 ? new Vector3(1f - jaw * t * t, 0.06f * t * t, 1f - jaw * 0.45f * t * t) : Plain;
            Blob(c, Vector3.UnitX * rx, Vector3.UnitY * r, Vector3.UnitZ * rz, _spec.Skin, Rigid(Rig18.Head), 14, 20, Warp);

            float eyeX = rx * (chibi ? 0.44f : 0.42f), eyeY = -r * (chibi ? 0.16f : 0.08f), size = r * (chibi ? 0.27f : hero ? 0.13f : 0.2f);
            Vector3 Face(float x, float y)
            {
                float t = y / r;
                var k = Warp(t, Plain);
                float ring = MathF.Sqrt(MathF.Max(0, 1 - t * t)), u = x / MathF.Max(rx * ring * k.X, 1e-5f);
                return c + new Vector3(x, y, rz * (ring * k.Z * MathF.Sqrt(MathF.Max(0, 1 - u * u)) + k.Y));
            }
            foreach (float sign in new[] { 1f, -1f })
            {
                Vector3 at = Face(eyeX * sign, eyeY), out1 = Vector3.Normalize(new Vector3((at.X - c.X) / (rx * rx), 0, (at.Z - c.Z) / (rz * rz)));
                var side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, out1));
                void Eye(Vector3 p, float w, float height, float push, Color color) =>
                    Blob(p + out1 * push, side * w, Vector3.UnitY * height, out1 * r * 0.045f, color, Rigid(Rig18.Head), 8, 12);
                if (!chibi) Eye(at, size * 0.86f, size * 0.92f, 0f, new Color(250, 250, 252, 255));
                Eye(at - side * size * (chibi ? 0 : 0.08f * sign), size * (chibi ? 0.74f : 0.6f), size * (chibi ? 1.15f : 0.84f), r * 0.012f, _spec.Eyes);
                Eye(at - side * size * 0.05f - Vector3.UnitY * size * 0.1f, size * 0.32f, size * 0.46f, r * 0.026f, Shade(_spec.Eyes, 0.35f));
                Eye(at + side * size * 0.2f + Vector3.UnitY * size * 0.38f, size * 0.2f, size * 0.24f, r * 0.036f, Color.White);
                Eye(at + Vector3.UnitY * size * (chibi ? 1.55f : 1.6f), size * 0.95f, size * 0.12f, r * 0.02f, Shade(_spec.Hair, 0.8f));
                Blob(c + new Vector3(rx * 0.98f * sign, -r * 0.14f, -rz * 0.02f), Vector3.UnitX * r * 0.09f, Vector3.UnitY * r * 0.2f, Vector3.UnitZ * r * 0.13f, _spec.Skin, Rigid(Rig18.Head), 6, 10);
            }

            var top = c + new Vector3(0, r * 0.13f, -rz * 0.14f);
            Vector3 HairWarp(float t, Vector3 _) => t < 0 ? new Vector3(1f - 0.12f * t * t, -0.32f * t * t, 1f - 0.35f * t * t) : Plain;
            Blob(top, Vector3.UnitX * rx * 1.1f, Vector3.UnitY * r * 1.0f, Vector3.UnitZ * rz * 1.06f, _spec.Hair, Rigid(Rig18.Head), 12, 20, (t, o) =>
            {
                var k = HairWarp(t, o);
                return t < 0.1f ? new Vector3(k.X, k.Y - 0.28f * Smooth((0.1f - t) * 1.6f), k.Z * (1f - 0.22f * Smooth((0.1f - t) * 1.6f))) : k;
            });
            int bangs = hero ? 4 : 5;
            for (int i = 0; i < bangs; i++)
            {
                float u = bangs == 1 ? 0 : i / (bangs - 1f) * 2 - 1, a = u * 1.05f;
                var dir = new Vector3(MathF.Sin(a) * rx * 1.04f, 0, MathF.Cos(a) * rz * 1.04f);
                var from = c + dir * 0.72f + Vector3.UnitY * r * 0.82f;
                float drop = r * (hero ? 0.3f : 0.22f) * (1f - MathF.Abs(u)) + (MathF.Abs(u) > 0.9f ? -r * 0.35f : 0f);
                Spike(from, c + dir * 1.03f + Vector3.UnitY * drop + Vector3.UnitX * (r * 0.1f * (i % 2 == 0 ? 1 : -1)), r * 0.34f, r * 0.13f, dir, _spec.Hair);
            }
            int back = hero ? 0 : 5;
            for (int i = 0; i < back; i++)
            {
                float u = i / (back - 1f) * 2 - 1;
                var from = top + new Vector3(u * rx * 0.75f, -r * 0.1f, -rz * 0.55f);
                Spike(from, top + new Vector3(u * rx * 1.15f, -r * (0.95f - 0.12f * MathF.Abs(u)), -rz * 1.12f), r * 0.32f, r * 0.24f, -Vector3.UnitZ, _spec.Hair);
            }
            if (!hero) Spike(top + new Vector3(0, r * 0.8f, 0), top + new Vector3(r * 0.16f, r * 1.24f, -r * 0.3f), r * 0.16f, r * 0.12f, Vector3.UnitZ, _spec.Hair);
        }
    }
}
