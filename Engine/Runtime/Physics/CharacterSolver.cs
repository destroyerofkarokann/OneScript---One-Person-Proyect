using System.Numerics;
using OneScript.Core;

namespace OneScript.Physics;

public sealed partial class PhysicsWorld
{
    const int MaxSubsteps = 32;
    const float CeilingY = -0.35f;

    struct Obstacle
    {
        public Entity Entity;
        public ShapeData Shape;
        public bool Dynamic;
    }

    Obstacle[] _obstacles = new Obstacle[64];
    int _obstacleCount;
    readonly List<(Entity A, Entity B, Vector3 Normal)> _characterHits = new();

    public void MoveCharacter(Entity e, Collider collider, ref Vector3 velocity, float dt, float minGroundY, float snap, out bool grounded, out Vector3 groundNormal)
    {
        grounded = false;
        groundNormal = Vector3.UnitY;
        if (!Enabled || dt <= 0) return;

        var shape = ShapeData.Upright(collider);
        var start = shape.P0;
        CollectObstacles(e, shape, velocity * dt, snap);

        int steps = Math.Clamp((int)MathF.Ceiling(velocity.Length() * dt / (shape.Radius * 0.5f)), 1, MaxSubsteps);
        for (int i = 0; i < steps; i++)
        {
            shape.Move(velocity * (dt / steps));
            Resolve(e, ref shape, ref velocity, minGroundY, ref grounded, ref groundNormal);
        }

        if (!grounded && snap > 0)
        {
            var probe = shape;
            var probeVelocity = new Vector3(velocity.X, MathF.Min(velocity.Y, 0), velocity.Z);
            bool found = false;
            var normal = Vector3.UnitY;
            probe.Move(new Vector3(0, -snap, 0));
            Resolve(e, ref probe, ref probeVelocity, minGroundY, ref found, ref normal);
            if (found && probe.P0.Y <= shape.P0.Y + 1e-4f)
            {
                shape = probe;
                velocity = probeVelocity;
                grounded = true;
                groundNormal = normal;
            }
        }

        var delta = shape.P0 - start;
        if (delta != Vector3.Zero) MoveWorld(e, delta);
        Array.Clear(_obstacles, 0, _obstacleCount);
        _obstacleCount = 0;
    }

    void CollectObstacles(Entity self, in ShapeData shape, Vector3 delta, float snap)
    {
        var area = shape.RoundBounds;
        var margin = new Vector3(shape.Radius * 0.5f + 0.05f);
        area.Min = Vector3.Min(area.Min, area.Min + delta) - margin - new Vector3(0, snap, 0);
        area.Max = Vector3.Max(area.Max, area.Max + delta) + margin;
        _obstacleCount = 0;
        var list = _scene.Entities;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (e == self || e.IsDestroyed) continue;
            var c = e.GetComponent<Collider>();
            if (c == null || !c.Enabled || c.IsTrigger || !e.ActiveInHierarchy) continue;
            if (!Overlap(area, c.WorldBounds)) continue;
            if (e.IsDescendantOf(self) || self.IsDescendantOf(e)) continue;
            if (_obstacleCount == _obstacles.Length) Array.Resize(ref _obstacles, _obstacles.Length * 2);
            _obstacles[_obstacleCount++] = new Obstacle
            {
                Entity = e,
                Shape = ShapeData.From(c),
                Dynamic = e.GetComponent<Rigidbody>() is { Enabled: true, IsKinematic: false }
            };
        }
    }

    void Resolve(Entity self, ref ShapeData shape, ref Vector3 velocity, float minGroundY, ref bool grounded, ref Vector3 groundNormal)
    {
        for (int iteration = 0; iteration < 4; iteration++)
        {
            bool moved = false;
            for (int i = 0; i < _obstacleCount; i++)
            {
                ref var o = ref _obstacles[i];
                if (!ShapeData.Penetration(shape, o.Shape, out var n, out float depth) || depth < 1e-6f) continue;
                bool walkable = n.Y >= minGroundY;
                if (o.Dynamic && !walkable) continue;
                moved = true;
                if (iteration == 0) _characterHits.Add((self, o.Entity, n));

                if (walkable)
                {
                    shape.Move(new Vector3(0, depth / n.Y, 0));
                    if (velocity.Y > 0.01f) continue;
                    velocity.Y = 0;
                    grounded = true;
                    groundNormal = n;
                }
                else if (n.Y < CeilingY)
                {
                    shape.Move(n * depth);
                    velocity.Y = MathF.Min(velocity.Y, 0);
                }
                else
                {
                    float flat = MathF.Sqrt(n.X * n.X + n.Z * n.Z);
                    var wall = new Vector3(n.X / flat, 0, n.Z / flat);
                    shape.Move(wall * (depth / flat));
                    velocity -= wall * MathF.Min(Vector3.Dot(velocity, wall), 0);
                }
            }
            if (!moved) break;
        }
        ResolveGround(ref shape, ref velocity, minGroundY, ref grounded, ref groundNormal);
    }

    void ResolveGround(ref ShapeData shape, ref Vector3 velocity, float minGroundY, ref bool grounded, ref Vector3 groundNormal)
    {
        if (Ground == null || !Ground.TryGetHeight(shape.P0.X, shape.P0.Z, out float h)) return;
        float sink = h - (shape.P0.Y - shape.Radius);
        if (sink < 0) return;
        var n = GroundNormalAt(shape.P0.X, shape.P0.Z, h);
        if (n.Y < minGroundY)
        {
            float flat = MathF.Sqrt(n.X * n.X + n.Z * n.Z);
            var down = new Vector3(n.X / flat, 0, n.Z / flat);
            velocity -= down * MathF.Min(Vector3.Dot(velocity, down), 0);
            velocity.Y = MathF.Max(velocity.Y, -6f);
            shape.Move(down * MathF.Min(sink * n.Y / flat, 0.3f));
            if (!Ground.TryGetHeight(shape.P0.X, shape.P0.Z, out h)) return;
            sink = MathF.Max(0, h - (shape.P0.Y - shape.Radius));
            shape.Move(new Vector3(0, sink, 0));
            return;
        }
        shape.Move(new Vector3(0, sink, 0));
        if (velocity.Y > 0.01f) return;
        velocity.Y = 0;
        grounded = true;
        groundNormal = n;
    }

    Vector3 GroundNormalAt(float x, float z, float h)
    {
        const float e = 0.25f;
        float dx = Ground!.TryGetHeight(x + e, z, out float hx) ? hx - h : 0;
        float dz = Ground.TryGetHeight(x, z + e, out float hz) ? hz - h : 0;
        return Vector3.Normalize(new Vector3(-dx, e, -dz));
    }

    void FlushCharacterHits()
    {
        for (int i = 0; i < _characterHits.Count; i++)
        {
            var (a, b, n) = _characterHits[i];
            if (a.IsDestroyed || b.IsDestroyed) continue;
            long key = Key(a, b);
            if (!_contacts.TryAdd(key, (a, b)) || _contactsPrev.ContainsKey(key)) continue;
            Fire("collision:enter", a, b, n, false);
        }
        _characterHits.Clear();
    }
}
