public class PlayerController : ScriptBehaviour
{
    public float Speed = 6.5f;
    public float JumpHeight = 2.0f;
    public float AttackCooldown = 0.5f;
    public float AttackRange = 2.6f;
    public float AttackArcDot = 0.15f;

    Rigidbody _rb;
    AnimPlayer _anim;
    float _cooldown;
    float _attackLock;
    Vector3 _spawn;

    public override void Start()
    {
        _rb = GetComponent<Rigidbody>();
        _anim = GetComponent<AnimPlayer>();
        _spawn = Position;
    }

    public override void Update(float dt)
    {
        if (_rb == null) return;
        _cooldown -= dt;
        _attackLock -= dt;

        var move = Input.GetVector("move_x", "move_y");
        var dir = new Vector3(-move.X, 0, move.Y);
        if (dir.LengthSquared() > 0.0001f)
        {
            dir = Vector3.Normalize(dir);
            if (dir.LengthSquared() > 0.01f)
            {
                var look = Quaternion.CreateFromYawPitchRoll(MathF.Atan2(dir.X, dir.Z), 0, 0);
                Entity.Rotation = Quaternion.Slerp(Entity.Rotation, look, 1f - MathF.Exp(-14f * dt));
            }
        }

        float controlScale = _attackLock > 0f ? 0.25f : 1f;
        _rb.Velocity = new Vector3(dir.X * Speed * controlScale, _rb.Velocity.Y, dir.Z * Speed * controlScale);

        if (Input.WasPressed("jump") && _rb.Jump(JumpHeight))
        {
            Particles.Burst("dust", Position, null, 0.8f);
        }

        if (Input.WasPressed("attack") && _cooldown <= 0f)
        {
            Attack();
        }

        if (Position.Y < -25f) ResetPlayer();
    }

    void Attack()
    {
        _cooldown = AttackCooldown;
        _attackLock = 0.28f;
        _anim?.Play(Engine.Anims.Get("Slash_M1"), false, 0.05f, 1f);

        After(0.12f, () =>
        {
            var fwd = Entity.Forward;
            var origin = Position + Vector3.UnitY;
            Particles.Burst("hit", origin + fwd * 1.2f, fwd, 0.9f);
            foreach (var e in Scene.Entities)
            {
                if (e.Tag != "enemy" || !e.ActiveInHierarchy) continue;
                var to = e.WorldPosition + Vector3.UnitY - origin;
                float d = to.Length();
                if (d > AttackRange || (d > 0.01f && Vector3.Dot(to / d, fwd) < AttackArcDot)) continue;
                Particles.Burst("explosion", e.WorldPosition + Vector3.UnitY, null, 0.7f);
                Cameras.Shake(0.25f, 0.2f);
                Engine.HitStop(0.06f);
            }
        });
    }

    void ResetPlayer()
    {
        Position = _spawn;
        if (_rb != null) _rb.Velocity = Vector3.Zero;
    }
}
