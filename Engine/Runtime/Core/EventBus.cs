namespace OneScript.Core;

public sealed class EventBus
{
    sealed class Subscription
    {
        public int Id;
        public string Event = "";
        public Action<object?> Handler = null!;
        public Entity? Owner;
        public bool Dead;
    }

    readonly Dictionary<string, List<Subscription>> _byEvent = new(StringComparer.Ordinal);
    readonly Dictionary<int, Subscription> _byId = new();
    int _nextId = 1;
    int _depth;
    bool _dirty;

    public int Subscribe(string eventName, Action<object?> handler, Entity? owner = null)
    {
        if (!_byEvent.TryGetValue(eventName, out var list))
            _byEvent[eventName] = list = new List<Subscription>(4);
        var sub = new Subscription { Id = _nextId++, Event = eventName, Handler = handler, Owner = owner };
        list.Add(sub);
        _byId[sub.Id] = sub;
        return sub.Id;
    }

    public int Subscribe(string eventName, Action handler, Entity? owner = null) =>
        Subscribe(eventName, _ => handler(), owner);

    public bool Unsubscribe(int id)
    {
        if (!_byId.Remove(id, out var sub)) return false;
        sub.Dead = true;
        _dirty = true;
        if (_depth == 0) Compact();
        return true;
    }

    public void Emit(string eventName, object? payload = null)
    {
        if (!_byEvent.TryGetValue(eventName, out var list)) return;
        _depth++;
        try
        {
            int count = list.Count;
            for (int i = 0; i < count; i++)
            {
                var sub = list[i];
                if (sub.Dead) continue;
                try { sub.Handler(payload); }
                catch (Exception ex) { Log.Exception($"Evento '{eventName}'", ex); }
            }
        }
        finally
        {
            _depth--;
        }
        if (_depth == 0 && _dirty) Compact();
    }

    public void RemoveOwner(Entity owner)
    {
        foreach (var sub in _byId.Values)
            if (sub.Owner == owner) sub.Dead = true;
        _dirty = true;
        if (_depth == 0) Compact();
    }

    public void Clear()
    {
        foreach (var sub in _byId.Values) sub.Dead = true;
        _byId.Clear();
        _dirty = true;
        if (_depth == 0) Compact();
    }

    public int Count => _byId.Count;

    void Compact()
    {
        if (!_dirty) return;
        _dirty = false;
        foreach (var list in _byEvent.Values)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (!list[i].Dead) continue;
                _byId.Remove(list[i].Id);
                list.RemoveAt(i);
            }
        }
    }
}
