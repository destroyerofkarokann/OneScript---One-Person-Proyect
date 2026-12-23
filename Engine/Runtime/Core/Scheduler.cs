namespace OneScript.Core;

public sealed class Scheduler
{
    struct Timer
    {
        public int Id;
        public float Remaining;
        public float Interval;
        public bool Repeat;
        public bool Dead;
        public Action Action;
        public Entity? Owner;
    }

    Timer[] _timers = new Timer[256];
    int _count;
    int _nextId = 1;

    public int Count => _count;

    public int After(float seconds, Action action, Entity? owner = null) => Add(seconds, 0, false, action, owner);

    public int Every(float seconds, Action action, Entity? owner = null, bool runNow = false)
    {
        float interval = MathF.Max(seconds, 0.001f);
        return Add(runNow ? 0 : interval, interval, true, action, owner);
    }

    int Add(float delay, float interval, bool repeat, Action action, Entity? owner)
    {
        if (_count == _timers.Length) Array.Resize(ref _timers, _timers.Length * 2);
        int id = _nextId++;
        _timers[_count++] = new Timer
        {
            Id = id, Remaining = MathF.Max(delay, 0), Interval = interval, Repeat = repeat, Action = action, Owner = owner
        };
        return id;
    }

    public bool Cancel(int id)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_timers[i].Id != id || _timers[i].Dead) continue;
            _timers[i].Dead = true;
            return true;
        }
        return false;
    }

    public void CancelOwner(Entity owner)
    {
        for (int i = 0; i < _count; i++)
            if (_timers[i].Owner == owner) _timers[i].Dead = true;
    }

    public void Clear()
    {
        Array.Clear(_timers, 0, _count);
        _count = 0;
    }

    public void Update(float dt)
    {
        int n = _count;
        for (int i = 0; i < n && i < _count; i++)
        {
            if (_timers[i].Dead || _timers[i].Action == null) continue;
            _timers[i].Remaining -= dt;
            if (_timers[i].Remaining > 0) continue;

            var action = _timers[i].Action;
            if (_timers[i].Repeat) _timers[i].Remaining = MathF.Max(_timers[i].Remaining + _timers[i].Interval, 0);
            else _timers[i].Dead = true;

            try { action(); }
            catch (Exception ex) { Log.Exception("Scheduler", ex); }
        }

        int write = 0;
        for (int read = 0; read < _count; read++)
        {
            if (_timers[read].Dead) continue;
            if (write != read) _timers[write] = _timers[read];
            write++;
        }
        if (write < _count) Array.Clear(_timers, write, _count - write);
        _count = write;
    }
}
