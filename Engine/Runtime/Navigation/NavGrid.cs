using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using OneScript.Graphics;
using OneScript.Physics;
using Raylib_cs;

namespace OneScript.Navigation;

public sealed class NavGrid
{
    const int MaxCells = 512 * 512;

    readonly SceneManager _scene;
    readonly IHeightProvider _ground;
    bool[] _blocked = Array.Empty<bool>();
    float[] _heights = Array.Empty<float>();
    float[] _g = Array.Empty<float>();
    float[] _f = Array.Empty<float>();
    int[] _parent = Array.Empty<int>();
    int[] _open = Array.Empty<int>();
    int[] _closed = Array.Empty<int>();
    int[] _heap = Array.Empty<int>();
    int _heapCount;
    int _generation;
    readonly List<int> _cells = new();

    public Vector3 Origin { get; private set; }
    public int Width { get; private set; }
    public int Depth { get; private set; }
    public float CellSize { get; private set; } = 0.5f;
    public bool Ready => Width > 0;
    public int BlockedCount { get; private set; }
    public float AgentRadius = 0.4f;
    public float AgentHeight = 1.8f;
    public float StepHeight = 0.45f;
    public float MaxSlope = 40f;
    public bool ShowDebug;

    public NavGrid(SceneManager scene, IHeightProvider ground, RenderPipeline renderer)
    {
        _scene = scene;
        _ground = ground;
        renderer.AddHook(RenderStage.DebugGizmos, DrawDebug);
    }

    public void Clear()
    {
        Width = Depth = 0;
        BlockedCount = 0;
    }

    public void Build(Vector3 center, Vector2 size, float cellSize)
    {
        CellSize = Math.Clamp(cellSize, 0.1f, 8f);
        int w = Math.Max(1, (int)MathF.Ceiling(size.X / CellSize));
        int d = Math.Max(1, (int)MathF.Ceiling(size.Y / CellSize));
        if ((long)w * d > MaxCells) throw new ArgumentException($"La grilla seria de {w}x{d} celdas (maximo {MaxCells}); sube cellSize o reduce size");
        Width = w;
        Depth = d;
        Origin = new Vector3(center.X - w * CellSize * 0.5f, center.Y, center.Z - d * CellSize * 0.5f);
        int n = w * d;
        if (_blocked.Length < n)
        {
            _blocked = new bool[n];
            _heights = new float[n];
            _g = new float[n];
            _f = new float[n];
            _parent = new int[n];
            _open = new int[n];
            _closed = new int[n];
            _heap = new int[n];
        }
        Array.Clear(_blocked, 0, n);
        Array.Clear(_open, 0, n);
        Array.Clear(_closed, 0, n);
        _generation = 0;

        for (int z = 0; z < d; z++)
        for (int x = 0; x < w; x++)
        {
            var p = CellCenter(x, z);
            _heights[z * w + x] = _ground.TryGetHeight(p.X, p.Z, out float h) ? h : center.Y;
        }

        float maxRise = MathF.Tan(Math.Clamp(MaxSlope, 1f, 89f) * MathUtil.Deg2Rad) * CellSize;
        for (int z = 0; z < d; z++)
        for (int x = 0; x < w; x++)
        {
            float h = _heights[z * w + x];
            if ((x > 0 && MathF.Abs(_heights[z * w + x - 1] - h) > maxRise) ||
                (z > 0 && MathF.Abs(_heights[(z - 1) * w + x] - h) > maxRise))
                _blocked[z * w + x] = true;
        }

        var list = _scene.Entities;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (!e.ActiveInHierarchy) continue;
            var c = e.GetComponent<Collider>();
            if (c == null || !c.Enabled || c.IsTrigger) continue;
            if (e.GetComponent<Rigidbody>() is { Enabled: true, IsKinematic: false }) continue;
            if (e.GetComponent<NavAgent>() != null) continue;
            var b = c.WorldBounds;
            int x0 = Math.Max(0, (int)MathF.Floor((b.Min.X - AgentRadius - Origin.X) / CellSize));
            int x1 = Math.Min(w - 1, (int)MathF.Floor((b.Max.X + AgentRadius - Origin.X) / CellSize));
            int z0 = Math.Max(0, (int)MathF.Floor((b.Min.Z - AgentRadius - Origin.Z) / CellSize));
            int z1 = Math.Min(d - 1, (int)MathF.Floor((b.Max.Z + AgentRadius - Origin.Z) / CellSize));
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                float h = _heights[z * w + x];
                if (b.Max.Y > h + StepHeight && b.Min.Y < h + AgentHeight) _blocked[z * w + x] = true;
            }
        }

        int blocked = 0;
        for (int i = 0; i < n; i++) if (_blocked[i]) blocked++;
        BlockedCount = blocked;
        Log.Info($"NavGrid {w}x{d} ({CellSize:0.##} m), bloqueadas {blocked}");
    }

    public Vector3 CellCenter(int x, int z) => new(Origin.X + (x + 0.5f) * CellSize, Origin.Y, Origin.Z + (z + 0.5f) * CellSize);

    Vector3 CellPoint(int index)
    {
        var p = CellCenter(index % Width, index / Width);
        p.Y = _heights[index];
        return p;
    }

    public bool TryCell(Vector3 p, out int x, out int z)
    {
        x = (int)MathF.Floor((p.X - Origin.X) / CellSize);
        z = (int)MathF.Floor((p.Z - Origin.Z) / CellSize);
        return Ready && x >= 0 && z >= 0 && x < Width && z < Depth;
    }

    public bool IsWalkable(Vector3 p) => TryCell(p, out int x, out int z) && !_blocked[z * Width + x];

    public bool TryHeight(Vector3 p, out float h)
    {
        h = 0;
        if (!TryCell(p, out int x, out int z)) return false;
        h = _heights[z * Width + x];
        return true;
    }

    int Nearest(int x, int z)
    {
        x = Math.Clamp(x, 0, Width - 1);
        z = Math.Clamp(z, 0, Depth - 1);
        if (!_blocked[z * Width + x]) return z * Width + x;
        for (int r = 1; r < 12; r++)
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Abs(dx) != r && Math.Abs(dz) != r) continue;
            int nx = x + dx, nz = z + dz;
            if (nx < 0 || nz < 0 || nx >= Width || nz >= Depth) continue;
            if (!_blocked[nz * Width + nx]) return nz * Width + nx;
        }
        return -1;
    }

    public bool FindPath(Vector3 from, Vector3 to, List<Vector3> path)
    {
        path.Clear();
        if (!Ready) return false;
        TryCell(from, out int sx, out int sz);
        TryCell(to, out int gx, out int gz);
        int start = Nearest(sx, sz), goal = Nearest(gx, gz);
        if (start < 0 || goal < 0) return false;

        _generation++;
        if (_generation == int.MaxValue)
        {
            Array.Clear(_open);
            Array.Clear(_closed);
            _generation = 1;
        }
        int gen = _generation;
        _heapCount = 0;
        _g[start] = 0;
        _f[start] = Heuristic(start, goal);
        _parent[start] = -1;
        _open[start] = gen;
        Push(start);

        bool found = false;
        while (_heapCount > 0)
        {
            int cur = Pop();
            if (_closed[cur] == gen) continue;
            _closed[cur] = gen;
            if (cur == goal)
            {
                found = true;
                break;
            }
            int cx = cur % Width, cz = cur / Width;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dz == 0) continue;
                int nx = cx + dx, nz = cz + dz;
                if (nx < 0 || nz < 0 || nx >= Width || nz >= Depth) continue;
                int ni = nz * Width + nx;
                if (_blocked[ni] || _closed[ni] == gen) continue;
                if (dx != 0 && dz != 0 && (_blocked[cz * Width + nx] || _blocked[nz * Width + cx])) continue;
                if (MathF.Abs(_heights[ni] - _heights[cur]) > StepHeight + CellSize) continue;
                float cost = _g[cur] + (dx != 0 && dz != 0 ? 1.41421f : 1f);
                if (_open[ni] == gen && cost >= _g[ni]) continue;
                _open[ni] = gen;
                _g[ni] = cost;
                _f[ni] = cost + Heuristic(ni, goal);
                _parent[ni] = cur;
                Push(ni);
            }
        }
        if (!found) return false;

        _cells.Clear();
        for (int c = goal; c != -1; c = _parent[c]) _cells.Add(c);
        _cells.Reverse();

        int anchor = 0;
        for (int i = 1; i < _cells.Count; i++)
        {
            if (i < _cells.Count - 1 && Visible(_cells[anchor], _cells[i + 1])) continue;
            path.Add(CellPoint(_cells[i]));
            anchor = i;
        }
        if (path.Count > 0 && IsWalkable(to))
        {
            var last = to;
            if (TryHeight(to, out float h)) last.Y = h;
            path[^1] = last;
        }
        return true;
    }

    float Heuristic(int a, int b)
    {
        int dx = Math.Abs(a % Width - b % Width), dz = Math.Abs(a / Width - b / Width);
        return Math.Max(dx, dz) + 0.41421f * Math.Min(dx, dz);
    }

    bool Visible(int a, int b)
    {
        int x0 = a % Width, z0 = a / Width, x1 = b % Width, z1 = b / Width;
        int dx = Math.Abs(x1 - x0), dz = Math.Abs(z1 - z0);
        int sx = x0 < x1 ? 1 : -1, sz = z0 < z1 ? 1 : -1;
        int err = dx - dz;
        float h = _heights[a];
        while (true)
        {
            int i = z0 * Width + x0;
            if (_blocked[i] || MathF.Abs(_heights[i] - h) > StepHeight + CellSize) return false;
            h = _heights[i];
            if (x0 == x1 && z0 == z1) return true;
            int e2 = 2 * err;
            if (e2 > -dz && e2 < dx)
            {
                if (_blocked[z0 * Width + x0 + sx] || _blocked[(z0 + sz) * Width + x0]) return false;
            }
            if (e2 > -dz) { err -= dz; x0 += sx; }
            if (e2 < dx) { err += dx; z0 += sz; }
        }
    }

    void Push(int node)
    {
        if (_heapCount == _heap.Length) Array.Resize(ref _heap, _heap.Length * 2);
        int i = _heapCount++;
        _heap[i] = node;
        while (i > 0)
        {
            int p = (i - 1) >> 1;
            if (_f[_heap[p]] <= _f[_heap[i]]) break;
            (_heap[p], _heap[i]) = (_heap[i], _heap[p]);
            i = p;
        }
    }

    int Pop()
    {
        int top = _heap[0];
        _heap[0] = _heap[--_heapCount];
        int i = 0;
        while (true)
        {
            int l = i * 2 + 1, r = l + 1, m = i;
            if (l < _heapCount && _f[_heap[l]] < _f[_heap[m]]) m = l;
            if (r < _heapCount && _f[_heap[r]] < _f[_heap[m]]) m = r;
            if (m == i) break;
            (_heap[m], _heap[i]) = (_heap[i], _heap[m]);
            i = m;
        }
        return top;
    }

    void DrawDebug(RenderContext ctx)
    {
        if (!ShowDebug || !Ready) return;
        int drawn = 0;
        var size = new Vector2(CellSize * 0.9f);
        for (int i = 0; i < Width * Depth && drawn < 20000; i++)
        {
            if (!_blocked[i]) continue;
            var p = CellPoint(i);
            if (Vector3.DistanceSquared(p, ctx.Camera.Position) > 60f * 60f) continue;
            Raylib.DrawPlane(p + new Vector3(0, 0.03f, 0), size, new Color(230, 60, 60, 140));
            drawn++;
        }
    }
}

public sealed class NavAgent : Component
{
    public override string TypeName => "NavAgent";

    public float Speed = 3.5f;
    public float TurnSpeed = 10f;
    public float StoppingDistance = 0.25f;
    public float RepathInterval = 0.5f;
    public string Target = "";
    public bool SnapToGround = true;

    readonly List<Vector3> _path = new();
    int _index;
    float _repath;
    Vector3 _lastGoal = new(float.NaN);

    public bool HasPath => _index < _path.Count;
    public IReadOnlyList<Vector3> Path => _path;
    public Vector3? Destination { get; private set; }
    public float RemainingDistance
    {
        get
        {
            if (!HasPath) return 0;
            float d = Vector3.Distance(Entity.WorldPosition, _path[_index]);
            for (int i = _index + 1; i < _path.Count; i++) d += Vector3.Distance(_path[i - 1], _path[i]);
            return d;
        }
    }

    public bool SetDestination(Vector3 goal)
    {
        var nav = Entity.Scene.Engine?.Nav;
        Destination = goal;
        _lastGoal = goal;
        _index = 0;
        if (nav == null || !nav.Ready)
        {
            _path.Clear();
            _path.Add(goal);
            return true;
        }
        if (nav.FindPath(Entity.WorldPosition, goal, _path)) return true;
        Log.Warn($"'{Entity.Name}' no encontro ruta hasta {goal}");
        return false;
    }

    public void Stop()
    {
        _path.Clear();
        _index = 0;
        Destination = null;
        var rb = Entity.GetComponent<Rigidbody>();
        if (rb is { IsKinematic: false }) rb.Velocity = new Vector3(0, rb.Velocity.Y, 0);
    }

    protected internal override void OnUpdate(float dt)
    {
        var engine = Entity.Scene.Engine;
        if (Target.Length > 0 && (_repath -= dt) <= 0)
        {
            _repath = RepathInterval;
            if (Entity.Scene.Find(Target) is { } t)
            {
                var goal = t.WorldPosition;
                if (float.IsNaN(_lastGoal.X) || Vector3.DistanceSquared(goal, _lastGoal) > 0.25f) SetDestination(goal);
            }
        }

        var rb = Entity.GetComponent<Rigidbody>();
        bool physical = rb is { Enabled: true, IsKinematic: false };
        if (!HasPath)
        {
            if (physical) rb!.Velocity = new Vector3(0, rb.Velocity.Y, 0);
            return;
        }

        var pos = Entity.WorldPosition;
        var next = _path[_index];
        var flat = new Vector3(next.X - pos.X, 0, next.Z - pos.Z);
        float dist = flat.Length();
        bool last = _index == _path.Count - 1;
        if (dist <= (last ? StoppingDistance : MathF.Max(StoppingDistance, 0.15f)))
        {
            _index++;
            if (!HasPath)
            {
                if (physical) rb!.Velocity = new Vector3(0, rb.Velocity.Y, 0);
                engine?.Events.Emit("nav:arrived", Entity);
            }
            return;
        }

        var dir = flat / dist;
        if (physical)
        {
            rb!.Velocity = new Vector3(dir.X * Speed, rb.Velocity.Y, dir.Z * Speed);
        }
        else
        {
            var step = dir * MathF.Min(Speed * dt, dist);
            if (SnapToGround && engine != null)
            {
                var p = pos + step;
                if (engine.Terrain.TryGetHeight(p.X, p.Z, out float h)) step.Y = h - pos.Y;
                else if (engine.Nav.TryHeight(p, out float nh)) step.Y = nh - pos.Y;
            }
            PhysicsWorld.MoveWorld(Entity, step);
        }

        var look = Quaternion.CreateFromYawPitchRoll(MathF.Atan2(dir.X, dir.Z), 0, 0);
        Entity.Rotation = Quaternion.Slerp(Entity.Rotation, look, MathUtil.Damp(TurnSpeed, dt));
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteNumber("speed", Speed);
        w.WriteNumber("turnSpeed", TurnSpeed);
        w.WriteNumber("stoppingDistance", StoppingDistance);
        w.WriteNumber("repathInterval", RepathInterval);
        w.WriteString("target", Target);
        w.WriteBoolean("snapToGround", SnapToGround);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        Speed = MathF.Max(d.Num("speed", Speed), 0f);
        TurnSpeed = MathF.Max(d.Num("turnSpeed", TurnSpeed), 0f);
        StoppingDistance = MathF.Max(d.Num("stoppingDistance", StoppingDistance), 0.01f);
        RepathInterval = MathF.Max(d.Num("repathInterval", RepathInterval), 0.05f);
        Target = d.Str("target", Target);
        SnapToGround = d.Flag("snapToGround", SnapToGround);
        Enabled = d.Flag("enabled", Enabled);
        if (d.Has("destination") && Entity != null) SetDestination(d.Vec3("destination", Vector3.Zero));
    }
}
