using System.Numerics;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Graphics;

public static class DebugDraw
{
    enum Kind : byte { Line, Box, Sphere }

    struct Command
    {
        public Kind Kind;
        public Vector3 A, B;
        public float Radius;
        public Color Color;
        public float Ttl;
    }

    static Command[] _commands = new Command[2048];
    static int _count;

    public static bool Enabled;
    public static bool ShowColliders = true;
    public static readonly Color ColliderColor = new(80, 255, 120, 255);
    public static readonly Color TriggerColor = new(255, 200, 60, 255);

    public static int Pending => _count;

    public static void Line(Vector3 a, Vector3 b, Color color, float duration = 0) =>
        Push(new Command { Kind = Kind.Line, A = a, B = b, Color = color, Ttl = duration });

    public static void Ray(Vector3 origin, Vector3 direction, float length, Color color, float duration = 0)
    {
        float len = direction.Length();
        if (len < 1e-6f) return;
        Line(origin, origin + direction / len * length, color, duration);
    }

    public static void Box(BoundingBox box, Color color, float duration = 0) =>
        Push(new Command { Kind = Kind.Box, A = box.Min, B = box.Max, Color = color, Ttl = duration });

    public static void Sphere(Vector3 center, float radius, Color color, float duration = 0) =>
        Push(new Command { Kind = Kind.Sphere, A = center, Radius = radius, Color = color, Ttl = duration });

    public static void Path(ReadOnlySpan<Vector3> points, Color color, float duration = 0)
    {
        for (int i = 1; i < points.Length; i++) Line(points[i - 1], points[i], color, duration);
    }

    public static void Clear() => _count = 0;

    static void Push(in Command c)
    {
        if (!Enabled) return;
        if (_count == _commands.Length)
        {
            if (_commands.Length >= 65536) return;
            Array.Resize(ref _commands, _commands.Length * 2);
        }
        _commands[_count++] = c;
    }

    internal static void Render(SceneManager scene, float dt)
    {
        if (!Enabled)
        {
            _count = 0;
            return;
        }

        if (ShowColliders)
        {
            var list = scene.Entities;
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i].GetComponent<Collider>();
                if (c == null || !c.Enabled || !list[i].ActiveInHierarchy) continue;
                var color = c.IsTrigger ? TriggerColor : ColliderColor;
                if (c.Shape == ColliderShape.Sphere) Raylib.DrawSphereWires(c.WorldCenter, c.WorldRadius, 8, 12, color);
                else Raylib.DrawBoundingBox(c.WorldBounds, color);
            }
        }

        int write = 0;
        for (int i = 0; i < _count; i++)
        {
            ref var cmd = ref _commands[i];
            switch (cmd.Kind)
            {
                case Kind.Line: Raylib.DrawLine3D(cmd.A, cmd.B, cmd.Color); break;
                case Kind.Box: Raylib.DrawBoundingBox(new BoundingBox(cmd.A, cmd.B), cmd.Color); break;
                case Kind.Sphere: Raylib.DrawSphereWires(cmd.A, cmd.Radius, 8, 12, cmd.Color); break;
            }
            cmd.Ttl -= dt;
            if (cmd.Ttl > 0) _commands[write++] = cmd;
        }
        _count = write;
    }
}
