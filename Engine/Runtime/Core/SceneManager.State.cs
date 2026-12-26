using System.Text;
using System.Text.Json;

namespace OneScript.Core;

public readonly record struct EntityState(int Id, string Json, int Order, int Sibling);

public sealed partial class SceneManager
{
    internal int NextId
    {
        get => _nextId;
        set => _nextId = Math.Max(_nextId, value);
    }

    public List<EntityState> CaptureTree(Entity root)
    {
        var list = new List<EntityState>();
        CaptureInto(root, list);
        return list;
    }

    void CaptureInto(Entity e, List<EntityState> list)
    {
        list.Add(new EntityState(e.Id, SerializeEntity(e), _entities.IndexOf(e), e.Parent?.IndexOfChild(e) ?? -1));
        for (int i = 0; i < e.Children.Count; i++) CaptureInto(e.Children[i], list);
    }

    public void ApplyStates(IReadOnlyList<EntityState> from, IReadOnlyList<EntityState> to)
    {
        if (_iterating > 0) throw new InvalidOperationException("No se puede restaurar el estado durante la simulacion");
        var before = from.ToDictionary(s => s.Id);
        var after = to.ToDictionary(s => s.Id);

        foreach (var s in from)
            if (!after.ContainsKey(s.Id) && FindById(s.Id) is { } gone) DestroyNow(gone);

        var missing = to.Where(s => FindById(s.Id) == null).ToArray();
        var created = new HashSet<int>();
        if (missing.Length > 0)
        {
            var text = new StringBuilder("[");
            for (int i = 0; i < missing.Length; i++) text.Append(i > 0 ? "," : "").Append(missing[i].Json);
            using var doc = JsonDocument.Parse(text.Append(']').ToString());
            CreateEntities(doc.RootElement, true, null, false);
            foreach (var s in missing) created.Add(s.Id);
        }

        foreach (var s in to)
        {
            if (created.Contains(s.Id) || FindById(s.Id) is not { } e) continue;
            if (!before.TryGetValue(s.Id, out var old) || old.Json == s.Json) continue;
            using var a = JsonDocument.Parse(old.Json);
            using var b = JsonDocument.Parse(s.Json);
            ApplyDiff(e, a.RootElement, b.RootElement);
        }

        bool Moved(EntityState s) => created.Contains(s.Id) || !before.TryGetValue(s.Id, out var old) || old.Order != s.Order || old.Sibling != s.Sibling || old.Json != s.Json;
        foreach (var s in to.Where(Moved).OrderBy(s => s.Order))
        {
            if (FindById(s.Id) is not { } e) continue;
            _entities.Remove(e);
            _entities.Insert(Math.Clamp(s.Order, 0, _entities.Count), e);
        }
        foreach (var s in to.Where(Moved).OrderBy(s => s.Sibling))
            if (s.Sibling >= 0 && FindById(s.Id) is { Parent: { } parent } e) parent.MoveChild(e, s.Sibling);

        UpdateTransforms();
    }

    static bool Differs(JsonElement a, JsonElement b, string key) =>
        !a.TryGetProperty(key, out var x) || !b.TryGetProperty(key, out var y) || x.GetRawText() != y.GetRawText();

    void ApplyDiff(Entity e, JsonElement a, JsonElement b)
    {
        if (Differs(a, b, "name")) Rename(e, UniqueNameFor(e, b.Str("name", e.Name)));
        if (Differs(a, b, "parent"))
        {
            int pid = b.Int("parent");
            e.SetParent(pid == 0 ? null : FindById(pid));
        }
        if (Differs(a, b, "active")) e.Active = b.Flag("active", e.Active);
        if (Differs(a, b, "tag")) e.Tag = b.Str("tag");
        if (Differs(a, b, "layer")) e.Layer = b.Int("layer");
        if (Differs(a, b, "position")) e.Position = b.Vec3("position", e.Position);
        if (Differs(a, b, "rotation")) e.Rotation = b.Rot("rotation", e.Rotation);
        if (Differs(a, b, "scale")) e.Scale = b.Scale3("scale", e.Scale);
        if (!Differs(a, b, "components")) return;

        var olds = a.GetProperty("components").EnumerateArray().ToDictionary(c => c.Str("type"), StringComparer.OrdinalIgnoreCase);
        var news = b.GetProperty("components").EnumerateArray().ToArray();
        foreach (var type in olds.Keys)
            if (!news.Any(c => c.Str("type").Equals(type, StringComparison.OrdinalIgnoreCase)) && e.GetComponent(type) is { } extra) e.RemoveComponent(extra);

        for (int i = 0; i < news.Length; i++)
        {
            var data = news[i];
            string type = data.Str("type");
            bool known = olds.TryGetValue(type, out var old);
            if (known && old.GetRawText() == data.GetRawText()) continue;
            var current = e.GetComponent(type);
            if (current != null && known && !LosesKeys(old, data))
            {
                current.Read(data);
                continue;
            }
            if (current != null) e.RemoveComponent(current);
            var fresh = ComponentFactory.Has(type) ? ComponentFactory.Create(type) : new MissingComponent(type);
            fresh.Read(data);
            e.AddComponent(fresh);
            e.MoveComponent(fresh, i);
        }
    }

    string UniqueNameFor(Entity e, string name) => Find(name) is { } other && other != e ? UniqueName(name) : name;

    static bool LosesKeys(JsonElement from, JsonElement to)
    {
        foreach (var p in from.EnumerateObject())
        {
            if (!to.TryGetProperty(p.Name, out var next)) return true;
            if (p.Value.ValueKind == JsonValueKind.Object && next.ValueKind == JsonValueKind.Object && LosesKeys(p.Value, next)) return true;
        }
        return false;
    }
}
