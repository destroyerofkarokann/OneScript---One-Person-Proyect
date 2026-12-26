using System;

public class ParkourController : ScriptBehaviour
{
    public float MoveSpeed = 7.5f;
    public float JumpForce = 5.5f;
    public float FallY = -6.0f;
    public float TriggerRadius = 3.0f;
    public float MouseSensitivity = 0.005f;
    public Vector3 RespawnPos = new Vector3(0, 1.5f, 0);

    Rigidbody _rb;
    ParkourGame _game;
    float _yaw;
    bool _mouseMode;

    public override void Start()
    {
        RespawnPos = Entity.Position;
        _rb = GetComponent<Rigidbody>();
        _yaw = MathF.Atan2(Entity.Forward.X, Entity.Forward.Z);
        BindInput();
        FindGame();
        // Bloquear el cursor para mouse-look en PC
        Input.CursorLocked = true;
    }

    void BindInput()
    {
        Input.Bind("pk_left", "key:A");
        Input.Bind("pk_left", "key:Left");
        Input.Bind("pk_right", "key:D");
        Input.Bind("pk_right", "key:Right");
        Input.Bind("pk_fwd", "key:W");
        Input.Bind("pk_fwd", "key:Up");
        Input.Bind("pk_back", "key:S");
        Input.Bind("pk_back", "key:Down");
        Input.DefineAxis("kb_x", "pk_left", "pk_right");
        Input.DefineAxis("kb_z", "pk_back", "pk_fwd");

        Input.Bind("jump", "key:Space");
        Input.Bind("jump", "pad:RightFaceDown");
    }

    void FindGame()
    {
        if (_game != null) return;
        foreach (var e in Scene.Entities)
        {
            var g = e.GetComponent<ParkourGame>();
            if (g != null) { _game = g; return; }
        }
    }

    public override void Update(float dt)
    {
        if (_game == null) FindGame();

        var pos = Entity.Position;
        if (pos.Y < FallY)
        {
            RespawnAt(RespawnPos);
            _game?.OnFall();
            return;
        }

        // Mouse look
        var md = Input.MouseDelta;
        if (md.LengthSquared() > 0.0001f)
        {
            if (!_mouseMode)
            {
                _mouseMode = true;
                Print("MOUSE MODE ACTIVADO");
            }
            _yaw += md.X * MouseSensitivity;
        }

        if (_rb != null)
        {
            var touch = Input.GetVector("move_x", "move_z");
            var kb = Input.GetVector("kb_x", "kb_z");
            float mx = touch.X + kb.X;
            float mz = touch.Y + kb.Y;

            Vector3 dir;
            if (_mouseMode)
            {
                // Movimiento relativo a la direccion del jugador
                Vector3 forward = new Vector3(MathF.Sin(_yaw), 0, MathF.Cos(_yaw));
                Vector3 right = new Vector3(MathF.Cos(_yaw), 0, -MathF.Sin(_yaw));
                dir = forward * mz + right * mx;
            }
            else
            {
                // Modo legacy (touch / teclado sin mouse)
                dir = new Vector3(mx, 0, -mz);
                if (dir.LengthSquared() > 0.0001f)
                {
                    float targetYaw = MathF.Atan2(dir.X, dir.Z);
                    float d = MathF.Atan2(MathF.Sin(targetYaw - _yaw), MathF.Cos(targetYaw - _yaw));
                    _yaw += d * (1f - MathF.Exp(-14f * dt));
                }
            }

            Entity.Rotation = Quaternion.CreateFromYawPitchRoll(_yaw, 0, 0);

            if (dir.LengthSquared() > 0.0001f)
            {
                dir = Vector3.Normalize(dir);
                _rb.Velocity = new Vector3(dir.X * MoveSpeed, _rb.Velocity.Y, dir.Z * MoveSpeed);
            }
            else
            {
                _rb.Velocity = new Vector3(0, _rb.Velocity.Y, 0);
            }

            if (Input.WasPressed("jump") && _rb.Jump(JumpForce))
            {
                Particles.Burst("dust", Position, null, 0.8f);
            }
        }

        foreach (var e in Scene.Entities)
        {
            if (!e.ActiveInHierarchy) continue;
            if (e.Tag == "checkpoint" && e.Active)
            {
                if (Vector3.Distance(e.WorldPosition, pos) < TriggerRadius)
                    _game?.ReachCheckpoint(e);
            }
            else if (e.Tag == "goal")
            {
                if (Vector3.Distance(e.WorldPosition, pos) < TriggerRadius)
                    _game?.ReachGoal();
            }
        }
    }

    public void RespawnAt(Vector3 targetPos)
    {
        RespawnPos = targetPos;
        Entity.Position = targetPos;
        if (_rb != null) _rb.Velocity = Vector3.Zero;
    }

    public void SetCheckpoint(Vector3 checkpointPos)
    {
        RespawnPos = checkpointPos + new Vector3(0, 1.5f, 0);
    }
}