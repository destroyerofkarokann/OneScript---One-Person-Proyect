using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using OneScript.Physics;
using Raylib_cs;

namespace OneScript.Gameplay;

public sealed class CharacterMotor : Component
{
    const float TerminalSpeed = 60f;

    public override string TypeName => "CharacterMotor";

    public float MoveSpeed = 6f;
    public float RotationSpeed = 12f;
    public float JumpForce = 8f;
    public float Gravity = 20f;
    public float Acceleration = 60f;
    public float AirControl = 0.45f;
    public float CoyoteTime = 0.12f;
    public float JumpBufferTime = 0.12f;
    public float SlopeLimit = 50f;
    public float SnapDistance = 0.3f;
    public bool UseInput = true;
    public bool RelativeToCamera = true;
    public string AxisX = "move_x";
    public string AxisY = "move_y";
    public string JumpAction = "jump";

    public Vector3 Velocity;
    public bool IsGrounded { get; private set; }
    public Vector3 GroundNormal { get; private set; } = Vector3.UnitY;
    public Vector3 MoveDirection { get; private set; }
    public int JumpCount { get; private set; }

    float _coyote, _buffer, _lock;

    public bool SteersByCamera => Enabled && UseInput && RelativeToCamera;

    public static Vector3 CameraRelative(in Camera3D camera, Vector2 input)
    {
        var view = camera.Target - camera.Position;
        var forward = new Vector3(view.X, 0, view.Z);
        if (forward.LengthSquared() < 1e-6f) forward = new Vector3(camera.Up.X, 0, camera.Up.Z);
        forward = forward.LengthSquared() < 1e-6f ? Vector3.UnitZ : Vector3.Normalize(forward);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var move = forward * input.Y + right * input.X;
        return move.LengthSquared() > 1f ? Vector3.Normalize(move) : move;
    }

    public void Move(Vector3 worldDirection)
    {
        worldDirection.Y = 0;
        MoveDirection = worldDirection.LengthSquared() > 1f ? Vector3.Normalize(worldDirection) : worldDirection;
    }

    public void Jump() => _buffer = MathF.Max(JumpBufferTime, Engine.FixedDt * 1.5f);

    public void AddImpulse(Vector3 impulse, float controlLock = 0f)
    {
        Velocity += impulse;
        _lock = MathF.Max(_lock, controlLock);
        if (impulse.Y <= 0) return;
        IsGrounded = false;
        _coyote = 0;
    }

    public void Teleport(Vector3 position)
    {
        Entity.Position = position;
        Velocity = Vector3.Zero;
        IsGrounded = false;
        _coyote = _buffer = _lock = 0;
    }

    protected internal override void OnStart()
    {
        Velocity = Vector3.Zero;
        MoveDirection = Vector3.Zero;
        IsGrounded = false;
        _coyote = _buffer = _lock = 0;
        if (Entity.GetComponent<Collider>() == null)
            Entity.AddComponent(new Collider { Shape = ColliderShape.Capsule, Radius = 0.4f, Height = 1.8f, Center = new Vector3(0, 0.9f, 0) });
        if (Entity.GetComponent<Rigidbody>() is { Enabled: true, IsKinematic: false } rb)
        {
            rb.IsKinematic = true;
            Log.Warn($"'{Entity.Name}' tiene CharacterMotor y Rigidbody: el Rigidbody pasa a cinematico");
        }
        if (UseInput) Entity.Scene.Engine?.Input.EnsureMovement(AxisX, AxisY, JumpAction);
    }

    protected internal override void OnUpdate(float dt)
    {
        if (Entity.Scene.Engine is not { } engine) return;
        if (UseInput)
        {
            var input = engine.Input.GetVector(AxisX, AxisY);
            Move(RelativeToCamera ? CameraRelative(engine.CurrentCamera, input) : new Vector3(-input.X, 0, input.Y));
            if (engine.Input.WasPressed(JumpAction)) Jump();
        }

        if (MoveDirection.LengthSquared() <= 0.001f || _lock > 0) return;
        var target = Quaternion.CreateFromYawPitchRoll(MathF.Atan2(MoveDirection.X, MoveDirection.Z), 0, 0);
        if (Entity.Parent != null) target = Quaternion.Inverse(Entity.Parent.WorldRotation) * target;
        Entity.Rotation = Quaternion.Normalize(Quaternion.Slerp(Entity.Rotation, target, MathUtil.Damp(RotationSpeed, dt)));
    }

    protected internal override void OnFixedUpdate(float dt)
    {
        if (Entity.Scene.Engine is not { } engine || Entity.GetComponent<Collider>() is not { } collider) return;

        _coyote = IsGrounded ? CoyoteTime : _coyote - dt;
        _lock -= dt;
        if (_lock <= 0)
        {
            var current = new Vector3(Velocity.X, 0, Velocity.Z);
            var gap = MoveDirection * MoveSpeed - current;
            float step = Acceleration * (IsGrounded ? 1f : AirControl) * dt;
            float length = gap.Length();
            var next = length <= step || length < 1e-6f ? current + gap : current + gap / length * step;
            Velocity = new Vector3(next.X, Velocity.Y, next.Z);
        }

        bool jumped = _buffer > 0 && (IsGrounded || _coyote > 0);
        if (jumped)
        {
            Velocity.Y = JumpForce;
            _buffer = 0;
            _coyote = 0;
            JumpCount++;
        }
        else _buffer -= dt;

        Velocity.Y = MathF.Max(Velocity.Y - Gravity * dt, -TerminalSpeed);
        float snap = IsGrounded && !jumped && Velocity.Y <= 0 ? SnapDistance : 0;
        engine.Physics.MoveCharacter(Entity, collider, ref Velocity, dt, MathF.Cos(SlopeLimit * MathUtil.Deg2Rad), snap, out bool grounded, out var normal);
        IsGrounded = grounded;
        GroundNormal = normal;
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteNumber("moveSpeed", MoveSpeed);
        w.WriteNumber("rotationSpeed", RotationSpeed);
        w.WriteNumber("jumpForce", JumpForce);
        w.WriteNumber("gravity", Gravity);
        w.WriteNumber("acceleration", Acceleration);
        w.WriteNumber("airControl", AirControl);
        w.WriteNumber("coyoteTime", CoyoteTime);
        w.WriteNumber("jumpBuffer", JumpBufferTime);
        w.WriteNumber("slopeLimit", SlopeLimit);
        w.WriteNumber("snapDistance", SnapDistance);
        w.WriteBoolean("useInput", UseInput);
        w.WriteBoolean("cameraRelative", RelativeToCamera);
        w.WriteString("axisX", AxisX);
        w.WriteString("axisY", AxisY);
        w.WriteString("jumpAction", JumpAction);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        MoveSpeed = MathF.Max(d.Num("moveSpeed", MoveSpeed), 0);
        RotationSpeed = MathF.Max(d.Num("rotationSpeed", RotationSpeed), 0);
        JumpForce = MathF.Max(d.Num("jumpForce", JumpForce), 0);
        Gravity = MathF.Max(d.Num("gravity", Gravity), 0);
        Acceleration = MathF.Max(d.Num("acceleration", Acceleration), 0);
        AirControl = Math.Clamp(d.Num("airControl", AirControl), 0f, 1f);
        CoyoteTime = Math.Clamp(d.Num("coyoteTime", CoyoteTime), 0f, 1f);
        JumpBufferTime = Math.Clamp(d.Num("jumpBuffer", JumpBufferTime), 0f, 1f);
        SlopeLimit = Math.Clamp(d.Num("slopeLimit", SlopeLimit), 1f, 85f);
        SnapDistance = Math.Clamp(d.Num("snapDistance", SnapDistance), 0f, 2f);
        UseInput = d.Flag("useInput", UseInput);
        RelativeToCamera = d.Flag("cameraRelative", RelativeToCamera);
        AxisX = d.Str("axisX", AxisX);
        AxisY = d.Str("axisY", AxisY);
        JumpAction = d.Str("jumpAction", JumpAction);
        Enabled = d.Flag("enabled", Enabled);
    }
}
