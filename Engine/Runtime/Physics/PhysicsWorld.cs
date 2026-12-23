using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Physics;

public interface IHeightProvider
{
    bool TryGetHeight(float x, float z, out float height);
}

public interface ICollisionListener
{
    void OnCollisionEnter(Entity other, Vector3 normal);
    void OnTriggerEnter(Entity other);
    void OnTriggerExit(Entity other);
}

public sealed class CollisionEvent
{
    public Entity A = null!;
    public Entity B = null!;
    public Vector3 Normal;
    public bool Trigger;
}

public sealed class Rigidbody : Component
{
    public override string TypeName => "Rigidbody";

    public float Mass = 1f;
    public Vector3 Velocity;
    public bool UseGravity = true;
    public float GravityScale = 1f;
    public bool IsKinematic;
    public float Drag = 0.05f;
    public float Friction = 0.5f;
    public float Bounciness;

    public bool Grounded { get; internal set; }
    public Vector3 GroundNormal { get; internal set; } = Vector3.UnitY;

    public float InverseMass => IsKinematic ? 0f : 1f / MathF.Max(Mass, 1e-4f);

    public void AddImpulse(Vector3 impulse) => Velocity += impulse * InverseMass;

    public void AddForce(Vector3 force, float dt) => Velocity += force * InverseMass * dt;

    public bool Jump(float height)
    {
        if (!Grounded) return false;
        float g = MathF.Abs(Entity.Scene.Engine?.Physics.Gravity.Y ?? 9.81f) * GravityScale;
        Velocity.Y = MathF.Sqrt(2f * g * MathF.Max(height, 0f));
        Grounded = false;
        return true;
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteNumber("mass", Mass);
        w.WriteVec3("velocity", Velocity);
        w.WriteBoolean("gravity", UseGravity);
        w.WriteNumber("gravityScale", GravityScale);
        w.WriteBoolean("kinematic", IsKinematic);
        w.WriteNumber("drag", Drag);
        w.WriteNumber("friction", Friction);
        w.WriteNumber("bounciness", Bounciness);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        Mass = MathF.Max(d.Num("mass", Mass), 1e-4f);
        Velocity = d.Vec3("velocity", Velocity);
        UseGravity = d.Flag("gravity", UseGravity);
        GravityScale = d.Num("gravityScale", GravityScale);
        IsKinematic = d.Flag("kinematic", IsKinematic);
        Drag = MathF.Max(d.Num("drag", Drag), 0f);
        Friction = MathF.Max(d.Num("friction", Friction), 0f);
        Bounciness = Math.Clamp(d.Num("bounciness", Bounciness), 0f, 1f);
        Enabled = d.Flag("enabled", Enabled);
    }
}

public sealed class PhysicsWorld
{
    struct Body
    {
        public Entity Entity;
        public Collider Collider;
        public Rigidbody? Rb;
        public BoundingBox Bounds;
        public bool Sphere;
        public bool Trigger;
        public bool HasBody;
        public float Radius;
    }

    sealed class MinX : IComparer<Body>
    {
        public static readonly MinX Instance = new();
        public int Compare(Body a, Body b) => a.Bounds.Min.X.CompareTo(b.Bounds.Min.X);
    }

    readonly SceneManager _scene;
    readonly EventBus _events;
    readonly SceneQuery _query;
    Body[] _bodies = new Body[256];
    int _count;
    Dictionary<long, (Entity A, Entity B)> _triggers = new();
    Dictionary<long, (Entity A, Entity B)> _triggersPrev = new();
    Dictionary<long, (Entity A, Entity B)> _contacts = new();
    Dictionary<long, (Entity A, Entity B)> _contactsPrev = new();
    readonly CollisionEvent _event = new();

    public Vector3 Gravity = new(0, -20f, 0);
    public bool Enabled = true;
    public float KillY = -500f;
    public IHeightProvider? Ground;

    public int BodyCount => _count;
    public int ContactCount => _contacts.Count;
    public int TriggerCount => _triggers.Count;

    public PhysicsWorld(SceneManager scene, EventBus events)
    {
        _scene = scene;
        _events = events;
        _query = new SceneQuery(scene);
    }

    public void Reset()
    {
        _count = 0;
        _triggers.Clear();
        _triggersPrev.Clear();
        _contacts.Clear();
        _contactsPrev.Clear();
        Array.Clear(_bodies);
    }

    public void Step(float dt)
    {
        if (!Enabled) return;
        Gather(dt);
        if (_count > 1) Array.Sort(_bodies, 0, _count, MinX.Instance);

        (_triggers, _triggersPrev) = (_triggersPrev, _triggers);
        (_contacts, _contactsPrev) = (_contactsPrev, _contacts);
        _triggers.Clear();
        _contacts.Clear();

        for (int i = 0; i < _count; i++)
        {
            float maxX = _bodies[i].Bounds.Max.X;
            for (int j = i + 1; j < _count && _bodies[j].Bounds.Min.X <= maxX; j++)
                Pair(i, j);
        }

        GroundPass();
        DispatchExits();
        for (int i = 0; i < _count; i++) _bodies[i] = default;
    }

    void Gather(float dt)
    {
        _count = 0;
        var list = _scene.Entities;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (!e.ActiveInHierarchy) continue;
            var c = e.GetComponent<Collider>();
            if (c == null || !c.Enabled) continue;
            var rb = e.GetComponent<Rigidbody>();
            bool dynamic = rb is { Enabled: true, IsKinematic: false };
            var bounds = c.WorldBounds;

            if (dynamic)
            {
                if (rb!.UseGravity) rb.Velocity += Gravity * rb.GravityScale * dt;
                if (rb.Grounded && rb.Friction > 0)
                {
                    float k = 1f / (1f + rb.Friction * 8f * dt);
                    rb.Velocity.X *= k;
                    rb.Velocity.Z *= k;
                }
                if (rb.Drag > 0) rb.Velocity *= 1f / (1f + rb.Drag * dt);
                rb.Grounded = false;
                var delta = rb.Velocity * dt;
                if (delta != Vector3.Zero)
                {
                    MoveWorld(e, delta);
                    bounds = new BoundingBox(bounds.Min + delta, bounds.Max + delta);
                }
                if (bounds.Max.Y < KillY)
                {
                    rb.Velocity = Vector3.Zero;
                    rb.IsKinematic = true;
                    Log.Warn($"'{e.Name}' cayo por debajo de {KillY} y quedo cinematico");
                }
            }

            if (_count == _bodies.Length) Array.Resize(ref _bodies, _bodies.Length * 2);
            ref var b = ref _bodies[_count++];
            b.Entity = e;
            b.Collider = c;
            b.Rb = dynamic ? rb : null;
            b.Bounds = bounds;
            b.Sphere = c.Shape == ColliderShape.Sphere;
            b.Trigger = c.IsTrigger;
            b.HasBody = rb is { Enabled: true };
            b.Radius = b.Sphere ? (bounds.Max.X - bounds.Min.X) * 0.5f : 0f;
        }
    }

    void Pair(int ia, int ib)
    {
        ref var a = ref _bodies[ia];
        ref var b = ref _bodies[ib];
        if (!a.HasBody && !b.HasBody) return;
        if (!Overlap(a.Bounds, b.Bounds)) return;
        if (a.Entity.IsDescendantOf(b.Entity) || b.Entity.IsDescendantOf(a.Entity)) return;

        long key = Key(a.Entity, b.Entity);
        if (a.Trigger || b.Trigger)
        {
            if (!a.HasBody && !b.HasBody) return;
            if (!_triggers.ContainsKey(key))
            {
                _triggers[key] = (a.Entity, b.Entity);
                if (!_triggersPrev.ContainsKey(key)) Fire("trigger:enter", a.Entity, b.Entity, Vector3.Zero, true);
            }
            return;
        }

        if (!Penetration(a, b, out var normal, out float depth) || depth <= 0f) return;

        float invA = a.Rb?.InverseMass ?? 0f;
        float invB = b.Rb?.InverseMass ?? 0f;
        float total = invA + invB;
        if (total <= 0f) return;

        if (invA > 0)
        {
            var corr = normal * (depth * invA / total);
            MoveWorld(a.Entity, corr);
            a.Bounds = new BoundingBox(a.Bounds.Min + corr, a.Bounds.Max + corr);
        }
        if (invB > 0)
        {
            var corr = -normal * (depth * invB / total);
            MoveWorld(b.Entity, corr);
            b.Bounds = new BoundingBox(b.Bounds.Min + corr, b.Bounds.Max + corr);
        }

        var va = a.Rb?.Velocity ?? Vector3.Zero;
        var vb = b.Rb?.Velocity ?? Vector3.Zero;
        float vn = Vector3.Dot(va - vb, normal);
        if (vn < 0)
        {
            float e = vn < -1.5f ? MathF.Max(a.Rb?.Bounciness ?? 0f, b.Rb?.Bounciness ?? 0f) : 0f;
            float j = -(1f + e) * vn / total;
            if (a.Rb != null) a.Rb.Velocity += normal * (j * invA);
            if (b.Rb != null) b.Rb.Velocity -= normal * (j * invB);
        }

        if (normal.Y > 0.6f && a.Rb != null)
        {
            a.Rb.Grounded = true;
            a.Rb.GroundNormal = normal;
        }
        if (normal.Y < -0.6f && b.Rb != null)
        {
            b.Rb.Grounded = true;
            b.Rb.GroundNormal = -normal;
        }

        if (!_contacts.ContainsKey(key))
        {
            _contacts[key] = (a.Entity, b.Entity);
            if (!_contactsPrev.ContainsKey(key)) Fire("collision:enter", a.Entity, b.Entity, normal, false);
        }
    }

    void GroundPass()
    {
        if (Ground == null) return;
        for (int i = 0; i < _count; i++)
        {
            ref var b = ref _bodies[i];
            if (b.Rb == null || b.Trigger) continue;
            var center = (b.Bounds.Min + b.Bounds.Max) * 0.5f;
            if (!Ground.TryGetHeight(center.X, center.Z, out float h) || b.Bounds.Min.Y >= h) continue;
            var corr = new Vector3(0, h - b.Bounds.Min.Y, 0);
            MoveWorld(b.Entity, corr);
            b.Bounds = new BoundingBox(b.Bounds.Min + corr, b.Bounds.Max + corr);
            if (b.Rb.Velocity.Y < 0) b.Rb.Velocity.Y = b.Rb.Velocity.Y < -1.5f ? -b.Rb.Velocity.Y * b.Rb.Bounciness : 0f;
            b.Rb.Grounded = true;
            b.Rb.GroundNormal = Vector3.UnitY;
        }
    }

    void DispatchExits()
    {
        foreach (var (key, pair) in _triggersPrev)
        {
            if (_triggers.ContainsKey(key)) continue;
            if (pair.A.IsDestroyed || pair.B.IsDestroyed) continue;
            Fire("trigger:exit", pair.A, pair.B, Vector3.Zero, true);
        }
    }

    void Fire(string name, Entity a, Entity b, Vector3 normal, bool trigger)
    {
        _event.A = a;
        _event.B = b;
        _event.Normal = normal;
        _event.Trigger = trigger;
        _events.Emit(name, _event);
        Notify(a, b, normal, name);
        Notify(b, a, -normal, name);
    }

    static void Notify(Entity self, Entity other, Vector3 normal, string name)
    {
        var comps = self.Components;
        for (int i = 0; i < comps.Count; i++)
        {
            if (comps[i] is not ICollisionListener l || !comps[i].Enabled) continue;
            try
            {
                switch (name)
                {
                    case "trigger:enter": l.OnTriggerEnter(other); break;
                    case "trigger:exit": l.OnTriggerExit(other); break;
                    default: l.OnCollisionEnter(other, normal); break;
                }
            }
            catch (Exception ex) { Log.Exception($"{comps[i].TypeName}.{name}", ex); }
        }
    }

    static long Key(Entity a, Entity b)
    {
        int x = Math.Min(a.Id, b.Id), y = Math.Max(a.Id, b.Id);
        return ((long)x << 32) | (uint)y;
    }

    static bool Overlap(in BoundingBox a, in BoundingBox b) =>
        a.Min.X <= b.Max.X && a.Max.X >= b.Min.X &&
        a.Min.Y <= b.Max.Y && a.Max.Y >= b.Min.Y &&
        a.Min.Z <= b.Max.Z && a.Max.Z >= b.Min.Z;

    static bool Penetration(in Body a, in Body b, out Vector3 normal, out float depth)
    {
        var ca = (a.Bounds.Min + a.Bounds.Max) * 0.5f;
        var cb = (b.Bounds.Min + b.Bounds.Max) * 0.5f;

        if (a.Sphere && b.Sphere)
        {
            var d = ca - cb;
            float dist = d.Length();
            depth = a.Radius + b.Radius - dist;
            normal = dist > 1e-5f ? d / dist : Vector3.UnitY;
            return true;
        }
        if (a.Sphere != b.Sphere)
        {
            bool aSphere = a.Sphere;
            var sc = aSphere ? ca : cb;
            float r = aSphere ? a.Radius : b.Radius;
            var box = aSphere ? b.Bounds : a.Bounds;
            var closest = Vector3.Clamp(sc, box.Min, box.Max);
            var d = sc - closest;
            float dist = d.Length();
            if (dist > 1e-5f)
            {
                depth = r - dist;
                normal = d / dist;
                if (!aSphere) normal = -normal;
                return true;
            }
        }

        float ox = MathF.Min(a.Bounds.Max.X, b.Bounds.Max.X) - MathF.Max(a.Bounds.Min.X, b.Bounds.Min.X);
        float oy = MathF.Min(a.Bounds.Max.Y, b.Bounds.Max.Y) - MathF.Max(a.Bounds.Min.Y, b.Bounds.Min.Y);
        float oz = MathF.Min(a.Bounds.Max.Z, b.Bounds.Max.Z) - MathF.Max(a.Bounds.Min.Z, b.Bounds.Min.Z);
        if (oy <= ox && oy <= oz)
        {
            depth = oy;
            normal = new Vector3(0, ca.Y >= cb.Y ? 1 : -1, 0);
        }
        else if (ox <= oz)
        {
            depth = ox;
            normal = new Vector3(ca.X >= cb.X ? 1 : -1, 0, 0);
        }
        else
        {
            depth = oz;
            normal = new Vector3(0, 0, ca.Z >= cb.Z ? 1 : -1);
        }
        return true;
    }

    public static void MoveWorld(Entity e, Vector3 delta)
    {
        if (e.Parent == null)
        {
            e.Position += delta;
            return;
        }
        if (Matrix4x4.Invert(e.Parent.WorldMatrix, out var inv)) e.Position += Vector3.TransformNormal(delta, inv);
    }

    public bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit hit, Entity? ignore = null, bool includeTriggers = false)
    {
        bool any = _query.Raycast(origin, direction, maxDistance, out hit, ignore, includeTriggers);
        if (Ground != null && direction.LengthSquared() > 1e-8f)
        {
            var dir = Vector3.Normalize(direction);
            float limit = any ? hit.Distance : maxDistance;
            if (MarchGround(origin, dir, limit, out float t))
            {
                hit = new RaycastHit { Entity = null!, Distance = t, Point = origin + dir * t };
                return true;
            }
        }
        return any;
    }

    bool MarchGround(Vector3 origin, Vector3 dir, float maxDistance, out float t)
    {
        t = 0;
        float step = 0.5f, prev = 0f;
        for (float s = 0; s <= maxDistance; s += step)
        {
            var p = origin + dir * s;
            if (Ground!.TryGetHeight(p.X, p.Z, out float h) && p.Y <= h)
            {
                float lo = prev, hi = s;
                for (int k = 0; k < 10; k++)
                {
                    float mid = (lo + hi) * 0.5f;
                    var m = origin + dir * mid;
                    if (Ground.TryGetHeight(m.X, m.Z, out float hm) && m.Y <= hm) hi = mid;
                    else lo = mid;
                }
                t = hi;
                return true;
            }
            prev = s;
        }
        return false;
    }
}
