public class Jugador : ScriptBehaviour
{
    public float Speed = 6.5f;
    public float JumpHeight = 1.8f;
    public int MaxLives = 3;
    public int Lives = 3;
    float _hurt;
    float _cooldown;
    Vector3 _spawn;
    int _jumps;
    CharacterMotor _motor;
    AnimPlayer _anim;
    Juego _game;

    public override void Start()
    {
        _motor = GetComponent<CharacterMotor>() ?? Entity.AddComponent(new CharacterMotor());
        _motor.MoveSpeed = Speed;
        _motor.JumpForce = MathF.Sqrt(2f * _motor.Gravity * JumpHeight);
        _motor.UseInput = true;
        _jumps = _motor.JumpCount;
        _anim = GetComponent<AnimPlayer>();
        _game = Find("Juego")?.GetComponent<Juego>();
        _spawn = Position;
        Lives = MaxLives;
    }

    public void ResetPlayer()
    {
        _motor?.Teleport(_spawn);
        Lives = MaxLives;
        _hurt = 0;
    }

    public override void Update(float dt)
    {
        if (_motor == null) return;
        _hurt -= dt;
        _cooldown -= dt;
        bool over = _game != null && _game.Over;
        _motor.UseInput = !over;
        if (over)
        {
            _motor.Move(Vector3.Zero);
            return;
        }

        if (_motor.JumpCount != _jumps)
        {
            _jumps = _motor.JumpCount;
            Particles.Burst("dust", Position, null, 0.8f);
            Audio.Play("Audio/salto.wav", Position, 0.5f);
        }
        if (Input.WasPressed("attack") && _cooldown <= 0) Attack();
        if (Position.Y < -30) ResetPlayer();
    }

    void Attack()
    {
        _cooldown = 0.45f;
        _anim?.Play(Engine.Anims.Get("golpe"), false, 0.05f, 1f);
        After(0.12f, () =>
        {
            var fwd = Entity.Forward;
            var origin = Position + Vector3.UnitY;
            Particles.Burst("hit", origin + fwd * 1.1f, fwd, 0.8f);
            foreach (var e in Scene.Entities)
            {
                if (e.Tag != "enemy" || !e.ActiveInHierarchy) continue;
                var to = e.WorldPosition + Vector3.UnitY - origin;
                float d = to.Length();
                if (d > 2.4f || (d > 0.01f && Vector3.Dot(to / d, fwd) < 0.2f)) continue;
                Particles.Burst("explosion", e.WorldPosition + Vector3.UnitY, null, 0.6f);
                Audio.Play("Audio/golpe.wav", e.WorldPosition);
                Cameras.Shake(0.25f, 0.2f);
                Engine.HitStop(0.06f);
                _game?.EnemyDefeated(e);
            }
        });
    }

    public override void OnTriggerEnter(Entity other)
    {
        if (other.Tag == "gem")
        {
            Particles.Burst("magic", other.WorldPosition, null, 1.4f);
            Audio.Play("Audio/moneda.wav", other.WorldPosition);
            _game?.CollectGem(other);
            return;
        }
        if (other.Tag != "enemy" || _hurt > 0 || (_game?.Over ?? false)) return;
        Lives--;
        _hurt = 1.2f;
        var away = Position - other.WorldPosition;
        away.Y = 0;
        away = away.LengthSquared() > 1e-4f ? Vector3.Normalize(away) : -Entity.Forward;
        _motor.Velocity = Vector3.Zero;
        _motor.AddImpulse(away * 11f + Vector3.UnitY * 7f, 0.35f);
        Cameras.Shake(0.5f, 0.35f);
        Engine.HitStop(0.1f);
        Particles.Burst("hit", Position + Vector3.UnitY * 1.2f, null, 1.3f);
        Audio.Play("Audio/dano.wav", Position);
        _game?.PlayerHurt(Lives);
    }
}
