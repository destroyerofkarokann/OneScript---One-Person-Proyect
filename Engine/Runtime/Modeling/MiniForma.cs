using System.Numerics;
using OneScript.Core;
using OneScript.Meshes;
using Raylib_cs;

namespace OneScript.Modeling;

public sealed class Forma
{
    readonly FormaMesh _mesh;

    public BakeOptions Options { get; private init; } = new();
    public IReadOnlyList<string> Notes { get; private init; } = Array.Empty<string>();

    Forma(FormaMesh mesh) => _mesh = mesh;

    public int Triangles => _mesh.TriangleCount;
    public int Faces => _mesh.F.Count;
    public bool IsClosed => _mesh.OpenEdges() == 0;
    public double Volume => _mesh.Volume();
    public (Vector3 Min, Vector3 Max) Bounds => _mesh.Bounds();
    public FormaMesh Mesh => _mesh.Clone();

    Forma With(FormaMesh mesh, string? note = null) =>
        new(mesh) { Options = Options, Notes = note == null ? Notes : Notes.Append(note).ToArray() };

    Forma Edit(Action<FormaMesh> edit)
    {
        var m = _mesh.Clone();
        edit(m);
        return With(m);
    }

    static float Positive(float v, string name) => v > 0 && float.IsFinite(v) ? v : throw JsonUtil.Bad(name, "mayor que 0");

    static int Segments(int n) => Math.Clamp(n, 3, FormaShapes.MaxSegments);

    public static Forma From(FormaMesh mesh) => new(mesh.Clone());

    public static Forma Parse(string text) => FormaParser.Parse(text);

    public static Forma Box(float width, float height, float depth) => new(FormaShapes.Box(new Vector3(Positive(width, "w"), Positive(height, "h"), Positive(depth, "d"))));

    public static Forma Sphere(float radius = 0.5f, int segments = 24) => new(FormaShapes.Sphere(Positive(radius, "r"), Math.Max(4, Segments(segments))));

    public static Forma Cylinder(float radius = 0.5f, float height = 1f, float? top = null, int segments = 24) =>
        new(FormaShapes.Frustum(Positive(radius, "r"), MathF.Max(0, top ?? radius), Positive(height, "h"), Segments(segments)));

    public static Forma Cone(float radius = 0.5f, float height = 1f, float top = 0f, int segments = 24) => Cylinder(radius, height, top, segments);

    public static Forma Prism(int sides = 6, float radius = 0.5f, float height = 1f, float? top = null) =>
        new(FormaShapes.Frustum(Positive(radius, "r"), MathF.Max(0, top ?? radius), Positive(height, "h"), Segments(sides), true));

    public static Forma Torus(float radius = 0.5f, float tube = 0.15f, int segments = 32, int sides = 16)
    {
        if (Positive(tube, "tube") >= Positive(radius, "r")) throw JsonUtil.Bad("tube", "menor que el radio del toro");
        return new(FormaShapes.Torus(radius, tube, Segments(segments), Segments(sides)));
    }

    public static Forma Capsule(float radius = 0.3f, float height = 1.2f, int segments = 20) =>
        new(FormaShapes.Capsule(Positive(radius, "r"), MathF.Max(Positive(height, "h"), radius * 2f), Math.Max(4, Segments(segments))));

    public static Forma Lathe(IReadOnlyList<Vector2> profile, int segments = 32, float angle = 360f) => new(FormaShapes.Lathe(profile, segments, angle, 0f));

    public static Forma Sweep(IReadOnlyList<Vector2> section, IReadOnlyList<Vector3> path, PathCurve curve = PathCurve.Catmull, int steps = 8, IReadOnlyList<float>? scale = null, float twist = 0f, bool closed = false) =>
        new(FormaShapes.Sweep(section, path, curve, steps, scale, twist, closed));

    public static Forma Sweep(string section, float radius, IReadOnlyList<Vector3> path, PathCurve curve = PathCurve.Catmull, int steps = 8, IReadOnlyList<float>? scale = null, float twist = 0f, bool closed = false, int segments = 12) =>
        Sweep(FormaShapes.Section(section, Positive(radius, "r"), Segments(segments)), path, curve, steps, scale, twist, closed);

    public static Forma Group(params Forma[] parts)
    {
        if (parts.Length == 0) throw new ArgumentException("group necesita al menos una pieza");
        var f = parts[0];
        for (int i = 1; i < parts.Length; i++) f = f.Add(parts[i]);
        return f;
    }

    public Forma Move(float x, float y, float z) => Edit(m => m.Transform(Matrix4x4.CreateTranslation(x, y, z)));

    public Forma Move(Vector3 v) => Move(v.X, v.Y, v.Z);

    public Forma Rotate(float x, float y, float z) => Edit(m => m.Transform(Matrix4x4.CreateFromQuaternion(MathUtil.FromEuler(new Vector3(x, y, z)))));

    public Forma Rotate(Quaternion q) => Edit(m => m.Transform(Matrix4x4.CreateFromQuaternion(q)));

    public Forma Scale(float x, float y, float z)
    {
        if (x == 0 || y == 0 || z == 0) throw JsonUtil.Bad("scale", "distinto de 0");
        return Edit(m => m.Transform(Matrix4x4.CreateScale(x, y, z)));
    }

    public Forma Scale(float s) => Scale(s, s, s);

    public Forma Mirror(char axis = 'x', bool keepPositive = true) => With(FormaOps.Mirror(_mesh, Axis(axis), keepPositive));

    static int Axis(char axis) => axis switch { 'x' or 'X' => 0, 'y' or 'Y' => 1, 'z' or 'Z' => 2, _ => throw JsonUtil.Bad("axis", "x, y o z") };

    public Forma Bevel(float width, string select = "edges", int segments = 1, float angle = FormaMesh.SharpAngle)
    {
        var m = _mesh.Clone();
        m.MergeCoplanar();
        var result = FormaOps.Bevel(m, FormaSelect.Edges(m, select, angle), width, segments, out float used);
        return With(result, used < width * 0.999f ? $"bevel reducido de {width:0.###} a {used:0.###} para caber en la pieza" : null);
    }

    public Forma Shell(float thickness, string? open = null, float outer = 0f) => With(FormaOps.Shell(_mesh, thickness, outer, open));

    public Forma Inset(float amount, string select = "top", float depth = 0f)
    {
        var m = _mesh.Clone();
        m.MergeCoplanar();
        return With(FormaOps.Inset(m, FormaSelect.Faces(m, select), amount, depth));
    }

    public Forma Extrude(float amount, string select = "top", float scale = 1f)
    {
        var m = _mesh.Clone();
        m.MergeCoplanar();
        return With(FormaOps.Extrude(m, FormaSelect.Faces(m, select), amount, Positive(scale, "scale")));
    }

    public Forma Subdivide(int levels = 1, float crease = 0f) => With(FormaOps.Subdivide(_mesh, levels, crease));

    public Forma Crease(string select = "edges", float sharpness = 100f) =>
        Edit(m =>
        {
            foreach (var e in FormaSelect.Edges(m, select)) m.Crease[e] = MathF.Max(0f, sharpness);
        });

    public Forma Union(Forma other) => Csg(other, CsgOp.Union);

    public Forma Subtract(Forma other) => Csg(other, CsgOp.Subtract);

    public Forma Cut(Forma other) => Subtract(other);

    public Forma Intersect(Forma other) => Csg(other, CsgOp.Intersect);

    Forma Csg(Forma other, CsgOp op) => With(FormaCsg.Run(_mesh, other._mesh, op));

    public Forma Add(Forma other)
    {
        var m = _mesh.Clone();
        m.Append(other._mesh);
        m.CheckSize();
        return new Forma(m) { Options = Options, Notes = Notes.Concat(other.Notes).ToArray() };
    }

    public Forma Color(Color color, string select = "all") =>
        Edit(m =>
        {
            foreach (int f in FormaSelect.Faces(m, select)) m.F[f].Color = color;
        });

    public Forma Color(string hex, string select = "all") => Color(JsonUtil.ParseColor(hex), select);

    public Forma Smooth(float angle) =>
        Edit(m =>
        {
            foreach (var f in m.F) f.Smooth = Math.Clamp(angle, 0f, 180f);
        });

    public Forma Uv(UvMode mode, float scale = 1f) => new(_mesh) { Options = Options with { Uv = mode, UvScale = scale }, Notes = Notes };

    public Forma Occlusion(float strength, float curvature = 0.12f) =>
        new(_mesh) { Options = Options with { Occlusion = Math.Clamp(strength, 0f, 1f), Curvature = Math.Clamp(curvature, 0f, 1f) }, Notes = Notes };

    public MeshData Build() => FormaBake.Bake(_mesh, Options);
}
