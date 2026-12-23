using System.Numerics;
using Raylib_cs;

namespace OneScript.Editor;

public sealed class EditorCamera
{
    public Vector3 Position = new(8, 6, 10);
    public float Yaw;
    public float Pitch;
    public float Speed = 8f;
    public float Fov = 60f;

    bool _looking;
    Vector3? _focusTarget;

    public EditorCamera() => LookAt(Vector3.Zero);

    public bool IsLooking => _looking;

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
        d = Vector3.Normalize(d);
        Yaw = MathF.Atan2(d.X, d.Z);
        Pitch = MathF.Asin(Math.Clamp(d.Y, -1f, 1f));
    }

    public void Set(Vector3 position, Vector3 target)
    {
        Position = position;
        _focusTarget = null;
        LookAt(target);
    }

    public void Focus(BoundingBox bounds)
    {
        var center = (bounds.Min + bounds.Max) * 0.5f;
        float radius = MathF.Max((bounds.Max - bounds.Min).Length() * 0.5f, 0.5f);
        float dist = radius / MathF.Tan(Fov * 0.5f * MathF.PI / 180f) * 1.3f;
        _focusTarget = center - Forward * dist;
    }

    public void Update(float dt, bool hovered)
    {
        bool rmb = Raylib.IsMouseButtonDown(MouseButton.Right);
        if (rmb && (hovered || _looking))
        {
            if (!_looking)
            {
                _looking = true;
                Raylib.DisableCursor();
            }
            var md = Raylib.GetMouseDelta();
            Yaw -= md.X * 0.0035f;
            Pitch = Math.Clamp(Pitch - md.Y * 0.0035f, -1.54f, 1.54f);

            float wheel = Raylib.GetMouseWheelMove();
            if (wheel != 0) Speed = Math.Clamp(Speed * (wheel > 0 ? 1.2f : 1 / 1.2f), 0.5f, 200f);

            var move = Vector3.Zero;
            if (Raylib.IsKeyDown(KeyboardKey.W)) move += Forward;
            if (Raylib.IsKeyDown(KeyboardKey.S)) move -= Forward;
            if (Raylib.IsKeyDown(KeyboardKey.D)) move += Right;
            if (Raylib.IsKeyDown(KeyboardKey.A)) move -= Right;
            if (Raylib.IsKeyDown(KeyboardKey.E)) move += Vector3.UnitY;
            if (Raylib.IsKeyDown(KeyboardKey.Q)) move -= Vector3.UnitY;
            if (move.LengthSquared() > 0)
            {
                float boost = Raylib.IsKeyDown(KeyboardKey.LeftShift) ? 4f : 1f;
                Position += Vector3.Normalize(move) * Speed * boost * dt;
                _focusTarget = null;
            }
        }
        else
        {
            if (_looking)
            {
                _looking = false;
                Raylib.EnableCursor();
            }
            float wheel = hovered ? Raylib.GetMouseWheelMove() : 0;
            if (wheel != 0)
            {
                Position += Forward * wheel * MathF.Max(Speed * 0.15f, 0.5f);
                _focusTarget = null;
            }
        }

        if (_focusTarget is { } t)
        {
            Position = Vector3.Lerp(Position, t, 1f - MathF.Exp(-12f * dt));
            if (Vector3.DistanceSquared(Position, t) < 1e-4f) _focusTarget = null;
        }
    }
}
