public class PlayerController : ScriptBehaviour
{
    public float Speed = 6.5f;
    public float JumpHeight = 2.0f;
    public float AttackCooldown = 0.5f;
    public float AttackRange = 2.6f;
    public float AttackArcDot = 0.15f;

    CharacterMotor _motor;
    int _jumps;
    AnimPlayer _anim;
    float _cooldown;
    float _attackLock;
    Vector3 _spawn;

    public override void Start()
    {
        _motor = GetComponent<CharacterMotor>() ?? Entity.AddComponent(new CharacterMotor());
        _motor.JumpForce = MathF.Sqrt(2f * _motor.Gravity * JumpHeight);
        _jumps = _motor.JumpCount;
        _anim = GetComponent<AnimPlayer>();
        _spawn = Position;
    }

    public override void Update(float dt)
    {
        if (_motor == null) return;
        _cooldown -= dt;
        _attackLock -= dt;

        _motor.MoveSpeed = Speed * (_attackLock > 0f ? 0.25f : 1f);
        if (_motor.JumpCount != _jumps)
        {
            _jumps = _motor.JumpCount;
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
        _motor?.Teleport(_spawn);
    }
}
