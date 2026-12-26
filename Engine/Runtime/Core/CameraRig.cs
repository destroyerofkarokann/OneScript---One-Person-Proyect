using System.Numerics;
using System.Text.Json;
using OneScript.Gameplay;
using Raylib_cs;

namespace OneScript.Core;

public enum CameraMode { Fixed, Follow, Orbit }

public sealed class CameraComponent : Component
{
    public override string TypeName => "Camera";

    public CameraMode Mode = CameraMode.Fixed;
    public string Target = "";
    public Vector3 Offset = new(0, 3, -6);
    public Vector3 LookOffset = new(0, 1.5f, 0);
    public float Smoothing = 8f;
    public float Fov = 60f;
    public int Priority;
    public float Distance = 6f;
    public float Yaw;
    public float Pitch = 20f;
    public float MinDistance = 0.8f;
    public float CollisionRadius = 0.3f;
    public bool AvoidCollisions = true;
    public bool Orthographic;
    public bool FollowRotation = true;
    public bool UserOrbit;
    public float LookSpeed = 1f;

    public float Glide;

    internal Vector3 SmoothedLook;
    internal Vector3 SmoothedPosition;
    internal bool HasState;

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("mode", Mode.ToString().ToLowerInvariant());
        w.WriteString("target", Target);
        w.WriteVec3("offset", Offset);
        w.WriteVec3("lookOffset", LookOffset);
        w.WriteNumber("smoothing", Smoothing);
        w.WriteNumber("fov", Fov);
        w.WriteNumber("priority", Priority);
        w.WriteNumber("distance", Distance);
        w.WriteNumber("yaw", Yaw);
        w.WriteNumber("pitch", Pitch);
        w.WriteNumber("minDistance", MinDistance);
        w.WriteNumber("collisionRadius", CollisionRadius);
        w.WriteBoolean("avoidCollisions", AvoidCollisions);
        w.WriteBoolean("orthographic", Orthographic);
        w.WriteBoolean("followRotation", FollowRotation);
        w.WriteBoolean("userOrbit", UserOrbit);
        w.WriteNumber("lookSpeed", LookSpeed);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        if (d.Has("mode"))
            Mode = Enum.TryParse<CameraMode>(d.Str("mode"), true, out var m) ? m : throw JsonUtil.Bad("mode", "fixed, follow u orbit");
        Target = d.Str("target", Target);
        Offset = d.Vec3("offset", Offset);
        LookOffset = d.Vec3("lookOffset", LookOffset);
        Smoothing = d.Num("smoothing", Smoothing);
        Fov = Math.Clamp(d.Num("fov", Fov), 5f, 150f);
        Priority = d.Int("priority", Priority);
        Distance = d.Num("distance", Distance);
        Yaw = d.Num("yaw", Yaw);
        Pitch = Math.Clamp(d.Num("pitch", Pitch), -89f, 89f);
        MinDistance = d.Num("minDistance", MinDistance);
        CollisionRadius = d.Num("collisionRadius", CollisionRadius);
        AvoidCollisions = d.Flag("avoidCollisions", AvoidCollisions);
        Orthographic = d.Flag("orthographic", Orthographic);
        FollowRotation = d.Flag("followRotation", FollowRotation);
        UserOrbit = d.Flag("userOrbit", UserOrbit);
        LookSpeed = Math.Clamp(d.Num("lookSpeed", LookSpeed), 0f, 20f);
        Enabled = d.Flag("enabled", Enabled);
        HasState = false;
    }
}

public sealed class CameraRig
{
    Camera3D _base = new()
    {
        Position = new Vector3(8, 6, 10),
        Target = Vector3.Zero,
        Up = Vector3.UnitY,
        FovY = 60,
        Projection = CameraProjection.Perspective
    };

    float _time;
    float _shakeTime, _shakeDuration, _shakeIntensity;
    float _kickTime, _kickDuration, _kickAmount;

    public Camera3D Camera { get; private set; }
    public CameraComponent? Active { get; private set; }
    public bool HasActive => Active != null;
    public ISceneRaycaster? Raycaster;

    public CameraRig() => Camera = _base;

    public void Shake(float intensity, float duration)
    {
        _shakeIntensity = MathF.Max(_shakeTime > 0 ? _shakeIntensity : 0, intensity);
        _shakeDuration = MathF.Max(duration, 0.01f);
        _shakeTime = _shakeDuration;
    }

    public void FovKick(float degrees, float duration)
    {
        _kickAmount = degrees;
        _kickDuration = MathF.Max(duration, 0.01f);
        _kickTime = _kickDuration;
    }

    public void ResetEffects()
    {
        _shakeTime = 0;
        _kickTime = 0;
    }

    public void Update(SceneManager scene, float dt)
    {
        _time += dt;
        Active = Pick(scene);
        if (Active != null) Compute(Active, scene, dt);
        Camera = ApplyEffects(_base, dt);
    }

    public Camera3D ApplyEffects(Camera3D cam, float dt)
    {
        if (_kickTime > 0)
        {
            _kickTime = MathF.Max(0, _kickTime - dt);
            cam.FovY += _kickAmount * (_kickTime / _kickDuration);
        }
        if (_shakeTime > 0)
        {
            _shakeTime = MathF.Max(0, _shakeTime - dt);
            float k = _shakeTime / _shakeDuration;
            float amp = _shakeIntensity * k * k;
            var offset = new Vector3(
                MathF.Sin(_time * 47.3f) + MathF.Sin(_time * 23.1f) * 0.5f,
                MathF.Sin(_time * 53.7f + 1.3f) + MathF.Sin(_time * 19.9f) * 0.5f,
                MathF.Sin(_time * 41.9f + 2.1f) * 0.5f) * amp;
            cam.Position += offset;
            cam.Target += offset * 0.6f;
        }
        return cam;
    }

    static CameraComponent? Pick(SceneManager scene)
    {
        CameraComponent? best = null;
        var list = scene.Entities;
        for (int i = 0; i < list.Count; i++)
        {
            var c = list[i].GetComponent<CameraComponent>();
            if (c == null || !c.Enabled || !list[i].ActiveInHierarchy) continue;
            if (best == null || c.Priority > best.Priority) best = c;
        }
        return best;
    }

    void Compute(CameraComponent c, SceneManager scene, float dt)
    {
        var self = c.Entity;
        var target = c.Target.Length > 0 ? scene.Find(c.Target) ?? self : self;
        Vector3 look, desired;

        switch (c.Mode)
        {
            case CameraMode.Follow:
                look = target.WorldPosition + c.LookOffset;
                bool turn = c.FollowRotation && target.GetComponent<CharacterMotor>() is not { SteersByCamera: true };
                desired = target.WorldPosition + (turn ? Vector3.Transform(c.Offset, target.WorldRotation) : c.Offset);
                desired = Avoid(c, look, desired, target);
                break;
            case CameraMode.Orbit:
                look = target.WorldPosition + c.LookOffset;
                if (c.UserOrbit && scene.Engine is { Simulating: true, Paused: false } engine)
                {
                    var drag = engine.Input.LookDelta * c.LookSpeed;
                    c.Yaw = (c.Yaw - drag.X) % 360f;
                    c.Pitch = Math.Clamp(c.Pitch + drag.Y, -30f, 80f);
                }
                float yaw = c.Yaw * MathUtil.Deg2Rad, pitch = c.Pitch * MathUtil.Deg2Rad;
                var dir = new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));
                desired = Avoid(c, look, look + dir * c.Distance, target);
                break;
            default:
                desired = self.WorldPosition;
                look = desired + self.Forward;
                if (c.Glide > 0)
                {
                    if (!c.HasState)
                    {
                        c.SmoothedPosition = _base.Position;
                        c.SmoothedLook = _base.Position + Vector3.Normalize(_base.Target - _base.Position);
                    }
                    float k = MathUtil.Damp(c.Glide, dt);
                    var heading = Vector3.Lerp(c.SmoothedLook - c.SmoothedPosition, look - desired, k);
                    desired = Vector3.Lerp(c.SmoothedPosition, desired, k);
                    look = desired + (heading.LengthSquared() > 1e-6f ? Vector3.Normalize(heading) : self.Forward);
                    c.SmoothedLook = look;
                }
                break;
        }

        Vector3 pos;
        if (!c.HasState || c.Smoothing <= 0 || c.Mode == CameraMode.Fixed)
        {
            pos = desired;
        }
        else
        {
            pos = Vector3.Lerp(c.SmoothedPosition, desired, MathUtil.Damp(c.Smoothing, dt));
            if (Vector3.DistanceSquared(look, desired) < Vector3.DistanceSquared(look, pos)) pos = desired;
        }
        c.SmoothedPosition = pos;
        c.HasState = true;

        if (Vector3.DistanceSquared(pos, look) < 1e-6f) look = pos + Vector3.UnitZ;
        _base.Position = pos;
        _base.Target = look;
        _base.Up = Vector3.UnitY;
        _base.FovY = c.Fov;
        _base.Projection = c.Orthographic ? CameraProjection.Orthographic : CameraProjection.Perspective;
    }

    Vector3 Avoid(CameraComponent c, Vector3 look, Vector3 desired, Entity ignore)
    {
        if (!c.AvoidCollisions || Raycaster == null) return desired;
        var toCam = desired - look;
        float dist = toCam.Length();
        if (dist < 1e-4f) return desired;
        var dir = toCam / dist;
        if (!Raycaster.Raycast(look, dir, dist + c.CollisionRadius, out var hit, ignore)) return desired;
        return look + dir * MathF.Max(c.MinDistance, hit.Distance - c.CollisionRadius);
    }
}
