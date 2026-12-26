using System.Numerics;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Editor;

public enum GizmoMode { Move, Rotate, Scale }

public enum GizmoAxis { None, X, Y, Z, All }

public sealed class TransformGizmo
{
    const int RingSegments = 48;
    const float PickRadius = 0.09f;
    const float InnerGap = 0.16f;
    const float MinScale = 0.01f;

    static readonly Color Red = new(235, 72, 72, 255);
    static readonly Color Green = new(96, 205, 88, 255);
    static readonly Color Blue = new(72, 130, 245, 255);
    static readonly Color Hot = new(255, 220, 70, 255);

    public GizmoMode Mode = GizmoMode.Move;
    public bool Local;
    public float MoveSnap = 0.5f;
    public float RotateSnap = 15f;
    public float ScaleSnap = 0.1f;

    Entity? _entity;
    Vector3 _axis, _origin, _startWorld, _startPosition, _startScale, _grabVector;
    Quaternion _startRotation, _startWorldRotation;
    float _grab, _size;
    bool _ringPlane;

    public GizmoAxis Hovered { get; private set; }
    public GizmoAxis Active { get; private set; }
    public bool Dragging => Active != GizmoAxis.None;

    public static float SizeAt(in Camera3D camera, Vector3 origin) =>
        MathF.Max((camera.Position - origin).Length() * MathF.Tan(camera.FovY * 0.5f * MathUtil.Deg2Rad) * 0.3f, 0.01f);

    public Vector3 AxisOf(Entity e, GizmoAxis axis)
    {
        var unit = axis switch { GizmoAxis.X => Vector3.UnitX, GizmoAxis.Y => Vector3.UnitY, _ => Vector3.UnitZ };
        if (Mode != GizmoMode.Scale && !Local) return unit;
        var v = Vector3.TransformNormal(unit, e.WorldMatrix);
        return v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : unit;
    }

    public GizmoAxis Pick(Ray ray, in Camera3D camera, Entity e)
    {
        var origin = e.WorldPosition;
        float size = SizeAt(camera, origin);
        var best = GizmoAxis.None;
        float bestDistance = PickRadius * size;
        if (Mode == GizmoMode.Scale && RayPoint(ray, origin) < 0.12f * size) return GizmoAxis.All;

        for (var axis = GizmoAxis.X; axis <= GizmoAxis.Z; axis++)
        {
            var dir = AxisOf(e, axis);
            float d = Mode == GizmoMode.Rotate
                ? RayRing(ray, origin, dir, size)
                : RaySegment(ray, origin + dir * (InnerGap * size), origin + dir * (1.15f * size));
            if (d >= bestDistance) continue;
            bestDistance = d;
            best = axis;
        }
        return best;
    }

    public void Hover(Ray ray, in Camera3D camera, Entity e) => Hovered = Pick(ray, camera, e);

    public void ClearHover() => Hovered = GizmoAxis.None;

    public bool Begin(Ray ray, in Camera3D camera, Entity e)
    {
        var axis = Pick(ray, camera, e);
        if (axis == GizmoAxis.None) return false;
        _entity = e;
        _origin = e.WorldPosition;
        _size = SizeAt(camera, _origin);
        _axis = axis == GizmoAxis.All ? Vector3.UnitY : AxisOf(e, axis);
        _startWorld = _origin;
        _startPosition = e.Position;
        _startRotation = e.Rotation;
        _startWorldRotation = e.WorldRotation;
        _startScale = e.Scale;

        if (Mode == GizmoMode.Rotate)
        {
            _ringPlane = MathF.Abs(Vector3.Dot(_axis, ray.Direction)) > 0.15f;
            if (_ringPlane)
            {
                if (!RayPlane(ray, _origin, _axis, out var p)) return false;
                _grabVector = Vector3.Normalize(p - _origin);
            }
            else
            {
                var toCamera = ray.Position - _origin;
                bool farSide = RayPlane(ray, _origin, _axis, out var q) && (q - _origin).Length() < _size * 1.3f && Vector3.Dot(q - _origin, toCamera) < 0;
                _grabVector = Vector3.Normalize(Vector3.Cross(_axis, farSide ? -toCamera : toCamera));
                if (!AlongAxis(ray, _origin, _grabVector, out _grab)) return false;
            }
        }
        else if (axis == GizmoAxis.All) _grab = AlongScreen(ray, camera);
        else if (!AlongAxis(ray, _origin, _axis, out _grab)) return false;

        Active = axis;
        return true;
    }

    public void Drag(Ray ray, in Camera3D camera, bool snap)
    {
        if (_entity is not { IsDestroyed: false } e || !Dragging) return;
        switch (Mode)
        {
            case GizmoMode.Move:
                if (!AlongAxis(ray, _origin, _axis, out float along)) return;
                e.Position = ToLocal(e, _startWorld + _axis * Snap(along - _grab, snap ? MoveSnap : 0));
                break;
            case GizmoMode.Rotate:
                if (!Angle(ray, out float angle)) return;
                angle = Snap(angle * MathUtil.Rad2Deg, snap ? RotateSnap : 0) * MathUtil.Deg2Rad;
                var world = Quaternion.CreateFromAxisAngle(_axis, angle) * _startWorldRotation;
                e.Rotation = Quaternion.Normalize(e.Parent != null ? Quaternion.Inverse(e.Parent.WorldRotation) * world : world);
                break;
            case GizmoMode.Scale:
                float factor;
                if (Active == GizmoAxis.All) factor = 1f + (AlongScreen(ray, camera) - _grab) / _size;
                else if (AlongAxis(ray, _origin, _axis, out float reach) && MathF.Abs(_grab) > 1e-4f) factor = reach / _grab;
                else return;
                factor = MathF.Max(Snap(factor, snap ? ScaleSnap : 0), MinScale);
                var mask = Active switch
                {
                    GizmoAxis.X => new Vector3(factor, 1, 1),
                    GizmoAxis.Y => new Vector3(1, factor, 1),
                    GizmoAxis.Z => new Vector3(1, 1, factor),
                    _ => new Vector3(factor)
                };
                e.Scale = _startScale * mask;
                break;
        }
    }

    public void End()
    {
        Active = GizmoAxis.None;
        _entity = null;
    }

    public void Cancel()
    {
        if (_entity is { IsDestroyed: false } e && Dragging)
        {
            e.Position = _startPosition;
            e.Rotation = _startRotation;
            e.Scale = _startScale;
        }
        End();
    }

    public void Draw(in Camera3D camera, Entity e)
    {
        var origin = e.WorldPosition;
        float size = SizeAt(camera, origin);
        Rlgl.DrawRenderBatchActive();
        Rlgl.DisableDepthTest();
        for (var axis = GizmoAxis.X; axis <= GizmoAxis.Z; axis++)
        {
            bool lit = Active == axis || (!Dragging && Hovered == axis);
            var color = lit ? Hot : axis switch { GizmoAxis.X => Red, GizmoAxis.Y => Green, _ => Blue };
            var dir = AxisOf(e, axis);
            float thick = size * (lit ? 0.02f : 0.013f);
            if (Mode == GizmoMode.Rotate)
            {
                DrawRing(origin, dir, size, thick, color);
                continue;
            }
            var tip = origin + dir * size;
            Raylib.DrawCylinderEx(origin, tip, thick, thick, 8, color);
            if (Mode == GizmoMode.Move) Raylib.DrawCylinderEx(tip, tip + dir * (size * 0.18f), size * 0.055f, 0, 12, color);
            else Raylib.DrawCubeV(tip, new Vector3(size * 0.1f), color);
        }
        if (Mode == GizmoMode.Scale)
            Raylib.DrawCubeV(origin, new Vector3(size * 0.13f), Active == GizmoAxis.All || (!Dragging && Hovered == GizmoAxis.All) ? Hot : Color.White);
        Rlgl.DrawRenderBatchActive();
        Rlgl.EnableDepthTest();
    }

    static void DrawRing(Vector3 origin, Vector3 axis, float radius, float thick, Color color)
    {
        Basis(axis, out var u, out var v);
        var previous = origin + u * radius;
        for (int i = 1; i <= RingSegments; i++)
        {
            float a = i * MathF.Tau / RingSegments;
            var next = origin + (u * MathF.Cos(a) + v * MathF.Sin(a)) * radius;
            Raylib.DrawCylinderEx(previous, next, thick, thick, 5, color);
            previous = next;
        }
    }

    bool Angle(Ray ray, out float angle)
    {
        angle = 0;
        if (!_ringPlane)
        {
            if (!AlongAxis(ray, _origin, _grabVector, out float along)) return false;
            angle = (along - _grab) / _size;
            return true;
        }
        if (!RayPlane(ray, _origin, _axis, out var p)) return false;
        var v = p - _origin;
        if (v.LengthSquared() < 1e-8f) return false;
        v = Vector3.Normalize(v);
        angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(_grabVector, v), _axis), Vector3.Dot(_grabVector, v));
        return true;
    }

    float AlongScreen(Ray ray, in Camera3D camera)
    {
        var forward = Vector3.Normalize(camera.Target - camera.Position);
        if (!RayPlane(ray, _origin, forward, out var p)) return _grab;
        var right = Vector3.Normalize(Vector3.Cross(forward, camera.Up));
        var up = Vector3.Cross(right, forward);
        return Vector3.Dot(p - _origin, right + up);
    }

    static Vector3 ToLocal(Entity e, Vector3 world) =>
        e.Parent != null && Matrix4x4.Invert(e.Parent.WorldMatrix, out var inverse) ? Vector3.Transform(world, inverse) : world;

    static float Snap(float value, float step) => step > 0 ? MathF.Round(value / step) * step : value;

    static void Basis(Vector3 axis, out Vector3 u, out Vector3 v)
    {
        u = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        v = Vector3.Cross(axis, u);
    }

    static bool RayPlane(Ray ray, Vector3 point, Vector3 normal, out Vector3 hit)
    {
        hit = default;
        float denominator = Vector3.Dot(ray.Direction, normal);
        if (MathF.Abs(denominator) < 1e-5f) return false;
        float t = Vector3.Dot(point - ray.Position, normal) / denominator;
        hit = ray.Position + ray.Direction * t;
        return t > 0;
    }

    static bool AlongAxis(Ray ray, Vector3 origin, Vector3 axis, out float along)
    {
        along = 0;
        var w = ray.Position - origin;
        float b = Vector3.Dot(axis, ray.Direction);
        float denominator = 1f - b * b;
        if (denominator < 1e-3f) return false;
        float aw = Vector3.Dot(axis, w), dw = Vector3.Dot(ray.Direction, w);
        along = (aw - b * dw) / denominator;
        return (b * aw - dw) / denominator > 0;
    }

    static float RayPoint(Ray ray, Vector3 p)
    {
        float t = Vector3.Dot(p - ray.Position, ray.Direction);
        return t <= 0 ? float.MaxValue : Vector3.Distance(ray.Position + ray.Direction * t, p);
    }

    static float RaySegment(Ray ray, Vector3 a, Vector3 b)
    {
        var d = b - a;
        float length = d.Length();
        if (length < 1e-6f) return RayPoint(ray, a);
        d /= length;
        return AlongAxis(ray, a, d, out float along) ? RayPoint(ray, a + d * Math.Clamp(along, 0, length)) : MathF.Min(RayPoint(ray, a), RayPoint(ray, b));
    }

    static float RayRing(Ray ray, Vector3 origin, Vector3 axis, float radius)
    {
        Basis(axis, out var u, out var v);
        float best = float.MaxValue;
        var previous = origin + u * radius;
        for (int i = 1; i <= RingSegments; i++)
        {
            float a = i * MathF.Tau / RingSegments;
            var next = origin + (u * MathF.Cos(a) + v * MathF.Sin(a)) * radius;
            best = MathF.Min(best, RaySegment(ray, previous, next));
            previous = next;
        }
        return best;
    }
}
