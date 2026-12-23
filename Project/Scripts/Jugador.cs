public class Jugador : ScriptBehaviour
{
    public float Speed = 6.5f;
    public float JumpHeight = 1.8f;
    public int MaxLives = 3;
    public int Lives = 3;
    float _hurt;
    float _cooldown;
    Vector3 _spawn;
    Rigidbody _rb;
    AnimPlayer _anim;
    Juego _game;

    public override void Start()
    {
        _rb = GetComponent<Rigidbody>();
        _anim = GetComponent<AnimPlayer>();
        _game = Find("Juego")?.GetComponent<Juego>();
        _spawn = Position;
        Lives = MaxLives;
    }

    public void ResetPlayer()
    {
        Position = _spawn;
        Lives = MaxLives;
        _hurt = 0;
        if (_rb != null) _rb.Velocity = Vector3.Zero;
    }

    public override void Update(float dt)
    {
        if (_rb == null) return;
        _hurt -= dt;
        _cooldown -= dt;
        if (_game != null && _game.Over)
        {
            _rb.Velocity = new Vector3(0, _rb.Velocity.Y, 0);
            return;
        }

        var move = Input.GetVector("move_x", "move_y");
        var dir = new Vector3(-move.X, 0, move.Y);
        if (_hurt < 0.85f) _rb.Velocity = new Vector3(dir.X * Speed, _rb.Velocity.Y, dir.Z * Speed);
        if (dir.LengthSquared() > 0.01f)
        {
            var look = Quaternion.CreateFromYawPitchRoll(MathF.Atan2(dir.X, dir.Z), 0, 0);
            Entity.Rotation = Quaternion.Slerp(Entity.Rotation, look, 1f - MathF.Exp(-12f * dt));
        }

        if (Input.WasPressed("jump") && _rb.Jump(JumpHeight))
        {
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
        _rb.Velocity = away * 11f + Vector3.UnitY * 7f;
        Cameras.Shake(0.5f, 0.35f);
        Engine.HitStop(0.1f);
        Particles.Burst("hit", Position + Vector3.UnitY * 1.2f, null, 1.3f);
        Audio.Play("Audio/dano.wav", Position);
        _game?.PlayerHurt(Lives);
    }
}
