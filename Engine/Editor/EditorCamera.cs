using System.Numerics;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Editor;

public sealed class EditorCamera
{
    const float MaxPitch = 1.54f;
    const float LookSensitivity = 0.0035f;
    const float OrbitSensitivity = 0.006f;

    enum Navigation { None, Fly, Orbit, Pan }

    public Vector3 Position = new(8, 6, 10);
    public float Yaw;
    public float Pitch;
    public float Speed = 8f;
    public float Fov = 60f;
    public float Distance = 14f;

    Navigation _navigation;
    Vector3? _focusTarget;
    float _zoomTarget = -1f;

    public EditorCamera() => Set(Position, Vector3.Zero);

    public bool IsLooking => _navigation != Navigation.None;

    public Vector3 Pivot => Position + Forward * Distance;

    public Vector3 Forward => new(MathF.Cos(Pitch) * MathF.Sin(Yaw), MathF.Sin(Pitch), MathF.Cos(Pitch) * MathF.Cos(Yaw));

    public Vector3 Right => Vector3.Normalize(Vector3.Cross(Forward, Vector3.UnitY));

    public Camera3D Camera => new()
    {
        Position = Position,
        Target = Position + Forward,
        Up = Vector3.UnitY,
        FovY = Fov,
        Projection = CameraProjection.Perspective
    };

    public void LookAt(Vector3 target)
    {
        var d = target - Position;
        if (d.LengthSquared() < 1e-6f) return;
        Distance = Math.Clamp(d.Length(), 0.2f, 2000f);
        d = Vector3.Normalize(d);
        Yaw = MathF.Atan2(d.X, d.Z);
        Pitch = MathF.Asin(Math.Clamp(d.Y, -1f, 1f));
    }

    public void Set(Vector3 position, Vector3 target)
    {
        Position = position;
        StopMotion();
        LookAt(target);
    }

    public void Focus(BoundingBox bounds)
    {
        var center = (bounds.Min + bounds.Max) * 0.5f;
        float radius = MathF.Max((bounds.Max - bounds.Min).Length() * 0.5f, 0.5f);
        Distance = radius / MathF.Tan(Fov * 0.5f * MathF.PI / 180f) * 1.3f;
        _zoomTarget = -1f;
        _focusTarget = center - Forward * Distance;
    }

    public void Look(Vector2 delta)
    {
        StopMotion();
        Turn(delta * LookSensitivity);
    }

    public void Fly(Vector3 direction, float dt, bool fast)
    {
        if (direction.LengthSquared() < 1e-6f) return;
        StopMotion();
        Position += Vector3.Normalize(direction) * Speed * (fast ? 2f : 1f) * dt;
    }

    public void Orbit(Vector2 delta)
    {
        StopMotion();
        var pivot = Pivot;
        Turn(delta * OrbitSensitivity);
        Position = pivot - Forward * Distance;
    }

    public void Pan(Vector2 delta, float viewHeight)
    {
        StopMotion();
        float unit = 2f * Distance * MathF.Tan(Fov * 0.5f * MathF.PI / 180f) / MathF.Max(viewHeight, 1f);
        var up = Vector3.Cross(Right, Forward);
        Position += (up * delta.Y - Right * delta.X) * unit;
    }

    public void Zoom(float steps)
    {
        _focusTarget = null;
        float from = _zoomTarget > 0 ? _zoomTarget : Distance;
        _zoomTarget = Math.Clamp(from * MathF.Pow(0.85f, steps), 0.2f, 2000f);
    }

    public void Advance(float dt)
    {
        if (_zoomTarget > 0)
        {
            var pivot = Pivot;
            Distance += (_zoomTarget - Distance) * MathUtil.Damp(14f, dt);
            if (MathF.Abs(_zoomTarget - Distance) < 0.001f * _zoomTarget)
            {
                Distance = _zoomTarget;
                _zoomTarget = -1f;
            }
            Position = pivot - Forward * Distance;
        }
        if (_focusTarget is not { } t) return;
        Position = Vector3.Lerp(Position, t, MathUtil.Damp(12f, dt));
        if (Vector3.DistanceSquared(Position, t) < 1e-4f) _focusTarget = null;
    }

    void Turn(Vector2 radians)
    {
        Yaw -= radians.X;
        Pitch = Math.Clamp(Pitch - radians.Y, -MaxPitch, MaxPitch);
    }

    void StopMotion()
    {
        _focusTarget = null;
        _zoomTarget = -1f;
    }

    static bool Held(KeyboardKey a, KeyboardKey b) => Raylib.IsKeyDown(a) || Raylib.IsKeyDown(b);

    public void Update(float dt, bool hovered, float viewHeight = 720f)
    {
        bool shift = Held(KeyboardKey.LeftShift, KeyboardKey.RightShift);
        bool alt = Held(KeyboardKey.LeftAlt, KeyboardKey.RightAlt);
        bool right = Raylib.IsMouseButtonDown(MouseButton.Right);
        bool middle = Raylib.IsMouseButtonDown(MouseButton.Middle);
        bool orbit = alt && Raylib.IsMouseButtonDown(MouseButton.Left);

        var wanted = right ? Navigation.Fly
            : middle ? shift ? Navigation.Pan : Navigation.Orbit
            : orbit ? Navigation.Orbit
            : Navigation.None;
        if (_navigation == Navigation.None && !hovered) wanted = Navigation.None;
        if (wanted != _navigation)
        {
            if (wanted == Navigation.Fly) Raylib.DisableCursor();
            else if (_navigation == Navigation.Fly) Raylib.EnableCursor();
            _navigation = wanted;
        }

        var delta = Raylib.GetMouseDelta();
        float wheel = Raylib.GetMouseWheelMove();
        switch (_navigation)
        {
            case Navigation.Fly:
                if (delta != Vector2.Zero) Look(delta);
                if (wheel != 0) Speed = Math.Clamp(Speed * (wheel > 0 ? 1.2f : 1 / 1.2f), 0.5f, 200f);
                var move = Vector3.Zero;
                if (Raylib.IsKeyDown(KeyboardKey.W)) move += Forward;
                if (Raylib.IsKeyDown(KeyboardKey.S)) move -= Forward;
                if (Raylib.IsKeyDown(KeyboardKey.D)) move += Right;
                if (Raylib.IsKeyDown(KeyboardKey.A)) move -= Right;
                if (Raylib.IsKeyDown(KeyboardKey.E)) move += Vector3.UnitY;
                if (Raylib.IsKeyDown(KeyboardKey.Q)) move -= Vector3.UnitY;
                Fly(move, dt, shift);
                break;
            case Navigation.Orbit:
                if (delta != Vector2.Zero) Orbit(delta);
                break;
            case Navigation.Pan:
                if (delta != Vector2.Zero) Pan(delta, viewHeight);
                break;
        }
        if (_navigation != Navigation.Fly && hovered && wheel != 0) Zoom(wheel);
        Advance(dt);
    }
}
