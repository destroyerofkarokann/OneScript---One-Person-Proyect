using System.Numerics;
using System.Text.Json;
using OneScript.Anim;
using OneScript.Core;
using OneScript.Modeling;

namespace OneScript.Gameplay;

public sealed class AnimatorRig18 : Component
{
    sealed class Action
    {
        public RigClip Procedural;
        public AnimClip? Clip;
        public float Time, Speed, Weight, FadeIn, FadeOut, Duration;
        public bool Active, Loop, Stopping, HitSent;
        public int NextEvent;
        public string Name = "";
    }

    static readonly AnimEvent HitEvent = new() { Type = AnimEventType.Event, Name = "hit" };

    public override string TypeName => "AnimatorRig18";
    protected internal override bool RunInEditMode => true;

    public string Clip = "auto";
    public float Fade = 0.18f;
    public float Speed = 1f;
    public float WalkSpeed = 2.2f;
    public float RunSpeed = 6f;
    public float Intensity = 1f;
    public float? MoveSpeed;

    readonly float[] _weight = { 1f, 0f, 0f, 0f };
    readonly Pose18[] _pose = { new(), new(), new(), new() };
    readonly Pose18 _base = new(), _over = new();
    readonly Action _a = new(), _b = new();
    readonly AnimEventArgs _args = new();
    float _idle, _gait, _jump, _air, _speed, _frozen, _baseFade = 0.18f;
    bool _hasLast;
    Vector3 _last;
    Action _front;

    public AnimatorRig18() => _front = _a;

    public RigClip Base { get; private set; } = RigClip.Idle;
    public float MeasuredSpeed => _speed;
    public string Current => _front.Active && !_front.Stopping ? _front.Name : Base.ToString();
    public float Time => _front.Active ? _front.Time : Base == RigClip.Idle ? _idle : _gait;
    public float Weight => _front.Active ? _front.Weight : 1f;
    public bool Busy => _front.Active && !_front.Stopping;

    public static bool TryClip(string name, out RigClip clip) => Enum.TryParse(name, true, out clip) && Enum.IsDefined(clip) && !char.IsDigit(name[0]);

    public void Play(string name, float? fade = null, float speed = 1f, bool? loop = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Falta el nombre del clip");
        if (name.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            Clip = "auto";
            _baseFade = fade ?? Fade;
            Stop(fade);
            return;
        }
        if (TryClip(name, out var clip))
        {
            bool repeat = loop ?? RigClips.Loops(clip);
            if (repeat && RigClips.Loops(clip))
            {
                Clip = clip.ToString().ToLowerInvariant();
                _baseFade = fade ?? Fade;
                Stop(fade);
                return;
            }
            Begin(clip.ToString(), clip, null, repeat, fade, speed);
            return;
        }
        var engine = Entity.Scene.Engine ?? throw new InvalidOperationException("El motor no esta listo");
        Play(engine.Anims.Get(name), loop, fade, speed);
    }

    public void Play(AnimClip clip, bool? loop = null, float? fade = null, float speed = 1f) => Begin(clip.Name, default, clip, loop ?? clip.Loop, fade, speed * clip.Speed);

    public void CrossFade(string name, float seconds) => Play(name, seconds);

    public void Attack(float speed = 1f) => Play("Attack", 0.06f, speed);

    void Begin(string name, RigClip procedural, AnimClip? clip, bool loop, float? fade, float speed)
    {
        if (_front.Active)
        {
            _front.Stopping = true;
            _front = _front == _a ? _b : _a;
        }
        var skeleton = Entity.GetComponent<UniversalRig18>()?.Skeleton;
        _front.Name = name;
        _front.Procedural = procedural;
        _front.Clip = clip;
        _front.Loop = loop;
        _front.Speed = Math.Clamp(speed, 0.01f, 20f);
        _front.Duration = clip?.Duration ?? (skeleton != null ? RigClips.Duration(procedural, skeleton) : 1f);
        _front.FadeIn = MathF.Max(0f, fade ?? MathF.Min(Fade, _front.Duration * 0.25f));
        _front.FadeOut = MathF.Max(0.02f, fade ?? Fade);
        _front.Time = 0f;
        _front.Weight = _front.FadeIn <= 0 ? 1f : 0f;
        _front.Active = true;
        _front.Stopping = _front.HitSent = false;
        _front.NextEvent = 0;
    }

    public void Stop(float? fade = null)
    {
        foreach (var a in new[] { _a, _b })
        {
            if (!a.Active) continue;
            if (fade is <= 0f)
            {
                a.Active = false;
                a.Weight = 0;
            }
            a.Stopping = true;
            if (fade is > 0f) a.FadeOut = fade.Value;
        }
    }

    public void Freeze(float seconds) => _frozen = MathF.Max(_frozen, seconds);

    public Entity AttachToBone(string bone, Entity item, Vector3? position = null, Quaternion? rotation = null)
    {
        var rig = Entity.GetComponent<UniversalRig18>() ?? throw new InvalidOperationException($"'{Entity.Name}' no tiene Rig18");
        return rig.Attach(item, bone, position, rotation);
    }

    protected internal override void OnUpdate(float dt)
    {
        var rig = Entity.GetComponent<UniversalRig18>();
        if (rig == null || !rig.Enabled || !rig.TryGetBones(out var bones) || dt <= 0) return;
        if (_frozen > 0)
        {
            _frozen -= dt;
            return;
        }
        Measure(dt);
        dt *= Speed;
        var k = rig.Skeleton;
        float vertical = SelectBase(dt);
        Advance(k, dt, vertical);
        Blend(k);
        Overlay(_front == _a ? _b : _a, k, dt);
        Overlay(_front, k, dt);

        for (int i = 0; i < Rig18.BoneCount; i++)
        {
            var bone = bones[i]!;
            bone.Rotation = _base.Rotation[i];
            bone.Position = k.Local[i];
        }
        bones[Rig18.Pelvis]!.Position += _base.Root;
    }

    void Measure(float dt)
    {
        var p = Entity.WorldPosition;
        if (_hasLast)
        {
            var v = (p - _last) / dt;
            v.Y = 0;
            float speed = MathF.Min(v.Length(), RunSpeed * 3f);
            _speed += (speed - _speed) * MathUtil.Damp(12f, dt);
        }
        _last = p;
        _hasLast = true;
    }

    float SelectBase(float dt)
    {
        if (!Clip.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            Base = TryClip(Clip, out var forced) && forced != RigClip.Attack ? forced : RigClip.Idle;
            return 0;
        }
        float speed = MoveSpeed ?? _speed, middle = (WalkSpeed + RunSpeed) * 0.5f;
        if (Entity.GetComponent<CharacterMotor>() is { Enabled: true } motor && Entity.Scene.Engine is { Simulating: true } && !motor.IsGrounded)
        {
            _air += dt;
            if (_air > 0.08f || motor.Velocity.Y > 1f)
            {
                Base = RigClip.Jump;
                return motor.Velocity.Y / MathF.Max(motor.JumpForce, 0.1f);
            }
        }
        else _air = 0;
        Base = speed < (Base == RigClip.Idle ? 0.25f : 0.15f) ? RigClip.Idle : speed > middle * (Base == RigClip.Run ? 0.92f : 1.08f) ? RigClip.Run : RigClip.Walk;
        return 0;
    }

    void Advance(RigSkeleton k, float dt, float vertical)
    {
        float step = _baseFade <= 0 ? 1f : dt / _baseFade, sum = 0;
        for (int i = 0; i < _weight.Length; i++)
        {
            _weight[i] = Math.Clamp(_weight[i] + (i == (int)Base ? step : -step), 0f, 1f);
            sum += _weight[i];
        }
        if (sum <= 0) _weight[(int)Base] = 1f;
        else
            for (int i = 0; i < _weight.Length; i++) _weight[i] /= sum;

        _idle = Wrap(_idle + dt / RigClips.Duration(RigClip.Idle, k));
        float speed = MoveSpeed ?? _speed;
        bool forced = !Clip.Equals("auto", StringComparison.OrdinalIgnoreCase);
        float cadence = Base == RigClip.Run ? Rate(RigClip.Run) : Rate(RigClip.Walk);
        if (_weight[(int)RigClip.Walk] + _weight[(int)RigClip.Run] > 0) _gait = Wrap(_gait + dt * cadence);
        else _gait = 0;

        float jump = Base != RigClip.Jump ? 0.5f : forced ? _jump = Wrap(_jump + dt / RigClips.Duration(RigClip.Jump, k)) : Math.Clamp(0.5f - vertical * 0.2f, 0.3f, 0.72f);
        if (_weight[0] > 0) RigClips.Sample(RigClip.Idle, _idle, Intensity, k, _pose[0]);
        if (_weight[1] > 0) RigClips.Sample(RigClip.Walk, _gait, Intensity, k, _pose[1]);
        if (_weight[2] > 0) RigClips.Sample(RigClip.Run, _gait, Intensity, k, _pose[2]);
        if (_weight[3] > 0) RigClips.Sample(RigClip.Jump, jump, Intensity, k, _pose[3]);

        float Rate(RigClip c) => forced || speed < 0.3f ? 1f / RigClips.Duration(c, k) : Math.Clamp(speed / RigClips.Stride(c, k), 0.6f, 3f);
    }

    static float Wrap(float p) => p - MathF.Floor(p);

    void Blend(RigSkeleton k)
    {
        _base.Root = Vector3.Zero;
        for (int c = 0; c < _weight.Length; c++)
            if (_weight[c] > 0) _base.Root += _pose[c].Root * _weight[c];
        for (int i = 0; i < Rig18.BoneCount; i++)
        {
            var sum = new Quaternion();
            for (int c = 0; c < _weight.Length; c++)
            {
                if (_weight[c] <= 0) continue;
                var q = _pose[c].Rotation[i];
                sum += q * (Quaternion.Dot(sum, q) < 0 ? -_weight[c] : _weight[c]);
            }
            _base.Rotation[i] = Quaternion.Normalize(sum);
        }
    }

    void Overlay(Action a, RigSkeleton k, float dt)
    {
        if (!a.Active) return;
        if (a.Stopping)
        {
            a.Weight -= dt / a.FadeOut;
            if (a.Weight <= 0)
            {
                a.Active = false;
                a.Weight = 0;
                return;
            }
        }
        else a.Weight = a.FadeIn <= 0 ? 1f : MathF.Min(1f, a.Weight + dt / a.FadeIn);

        a.Time += dt * a.Speed;
        Fire(a);
        if (a.Time >= a.Duration)
        {
            if (a.Loop && !a.Stopping)
            {
                a.Time %= a.Duration;
                a.NextEvent = 0;
                a.HitSent = false;
                Fire(a);
            }
            else
            {
                a.Time = a.Duration;
                a.Stopping = true;
            }
        }

        float moving = a.Clip == null && a.Procedural == RigClip.Attack ? Math.Clamp(_weight[1] + _weight[2] + _weight[3], 0f, 1f) : 0f;
        if (a.Clip == null) RigClips.Sample(a.Procedural, a.Time / a.Duration, Intensity, k, _over);
        float ease = a.Weight * a.Weight * (3f - 2f * a.Weight);
        for (int i = 0; i < Rig18.BoneCount; i++)
        {
            float w = ease * (i is Rig18.Pelvis or >= Rig18.ThighL ? 1f - moving : 1f);
            if (a.Clip == null) _base.Rotation[i] = Quaternion.Slerp(_base.Rotation[i], _over.Rotation[i], w);
            else if (a.Clip.Tracks18[i] is { } track)
            {
                AnimClip.Sample(track, a.Time, out var rotation, out var position);
                _base.Rotation[i] = Quaternion.Slerp(_base.Rotation[i], rotation, w);
                if (track.HasPosition && i is Rig18.Pelvis or Rig18.Spine) _base.Root = Vector3.Lerp(_base.Root, position, w);
            }
        }
        if (a.Clip == null) _base.Root = Vector3.Lerp(_base.Root, _over.Root, ease * (1f - moving));
    }

    void Fire(Action a)
    {
        if (a.Clip is { } clip)
        {
            while (a.NextEvent < clip.Events.Length && clip.Events[a.NextEvent].Time <= a.Time) Send(clip.Events[a.NextEvent++], a.Name);
            return;
        }
        if (a.Procedural != RigClip.Attack || a.HitSent || a.Time < a.Duration * RigClips.AttackHit) return;
        a.HitSent = true;
        Send(HitEvent, a.Name);
    }

    void Send(AnimEvent ev, string clip)
    {
        _args.Entity = Entity;
        _args.Event = ev;
        _args.Clip = clip;
        try
        {
            float freeze = AnimPlayer.Dispatch(Entity.Scene.Engine, _args);
            if (freeze > 0) Freeze(freeze);
        }
        catch (Exception ex) { Log.Exception($"{Entity.Name}: evento de animacion", ex); }
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("clip", Clip);
        w.WriteNumber("fade", Fade);
        w.WriteNumber("speed", Speed);
        w.WriteNumber("walkSpeed", WalkSpeed);
        w.WriteNumber("runSpeed", RunSpeed);
        w.WriteNumber("intensity", Intensity);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        if (d.Has("clip"))
        {
            string clip = d.Str("clip").ToLowerInvariant();
            if (clip != "auto" && (!TryClip(clip, out var c) || c == RigClip.Attack)) throw JsonUtil.Bad("clip", "auto, idle, walk, run o jump (para attack usa play)");
            Clip = clip;
        }
        Fade = Math.Clamp(d.Num("fade", Fade), 0f, 5f);
        Speed = Math.Clamp(d.Num("speed", Speed), 0f, 10f);
        WalkSpeed = Math.Clamp(d.Num("walkSpeed", WalkSpeed), 0.1f, 50f);
        RunSpeed = Math.Clamp(d.Num("runSpeed", RunSpeed), 0.1f, 100f);
        Intensity = Math.Clamp(d.Num("intensity", Intensity), 0f, 1.5f);
        if (d.Has("moveSpeed")) MoveSpeed = d.Num("moveSpeed") is var m && m >= 0 ? m : null;
        Enabled = d.Flag("enabled", Enabled);
    }
}
