using System.Text.Json;
using OneScript.Core;

namespace OneScript.Editor;

public interface IEditorCommand
{
    string Label { get; }
    void Undo();
    void Redo();
}

public sealed class CommandHistory
{
    const int Limit = 200;

    readonly List<IEditorCommand> _undo = new();
    readonly List<IEditorCommand> _redo = new();
    IEditorCommand? _saved;
    bool _savedLost;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;
    public string UndoLabel => CanUndo ? _undo[^1].Label : "";
    public string RedoLabel => CanRedo ? _redo[^1].Label : "";
    public bool Dirty => _savedLost || !ReferenceEquals(_undo.Count > 0 ? _undo[^1] : null, _saved);

    public void Push(IEditorCommand command)
    {
        if (_saved != null && _redo.Contains(_saved)) _savedLost = true;
        _undo.Add(command);
        _redo.Clear();
        if (_undo.Count <= Limit) return;
        if (_saved == null || ReferenceEquals(_undo[0], _saved)) _savedLost = true;
        _undo.RemoveAt(0);
    }

    public string? Undo() => Move(_undo, _redo, false);

    public string? Redo() => Move(_redo, _undo, true);

    static string? Move(List<IEditorCommand> from, List<IEditorCommand> to, bool redo)
    {
        if (from.Count == 0) return null;
        var command = from[^1];
        if (redo) command.Redo();
        else command.Undo();
        from.RemoveAt(from.Count - 1);
        to.Add(command);
        return command.Label;
    }

    public void MarkSaved()
    {
        _saved = _undo.Count > 0 ? _undo[^1] : null;
        _savedLost = false;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        MarkSaved();
    }
}

sealed class EntityCommand : IEditorCommand
{
    readonly SceneManager _scene;
    readonly EntityState[] _before, _after;

    public EntityCommand(SceneManager scene, string label, EntityState[] before, EntityState[] after)
    {
        _scene = scene;
        Label = label;
        _before = before;
        _after = after;
    }

    public string Label { get; }
    public void Undo() => _scene.ApplyStates(_after, _before);
    public void Redo() => _scene.ApplyStates(_before, _after);
}

sealed class EnvironmentCommand : IEditorCommand
{
    readonly SceneEdits _edits;
    readonly string _before, _after;

    public EnvironmentCommand(SceneEdits edits, string label, string before, string after)
    {
        _edits = edits;
        Label = label;
        _before = before;
        _after = after;
    }

    public string Label { get; }
    public void Undo() => _edits.RestoreEnvironment(_before);
    public void Redo() => _edits.RestoreEnvironment(_after);
}

public sealed class SceneEdits
{
    readonly Engine _engine;
    string _label = "";
    int _pendingId;
    List<EntityState>? _pending;
    string? _pendingEnvironment;

    public SceneEdits(Engine engine) => _engine = engine;

    public CommandHistory History { get; } = new();
    public bool Recording => !_engine.PlayMode.Playing && !_engine.PlayMode.Restoring;
    public bool Editing => _pending != null || _pendingEnvironment != null;

    SceneManager Scene => _engine.Scene;

    public string EnvironmentJson() => JsonUtil.Write(w =>
    {
        w.WriteStartObject();
        _engine.Environment.Write(w);
        w.WriteEndObject();
    });

    public void RestoreEnvironment(string json)
    {
        using var doc = JsonDocument.Parse(json);
        _engine.Environment.Reset();
        _engine.Environment.Read(doc.RootElement);
    }

    public Entity Create(string label, Func<Entity> make)
    {
        End();
        var e = make();
        Scene.UpdateTransforms();
        if (Recording) History.Push(new EntityCommand(Scene, label, Array.Empty<EntityState>(), Scene.CaptureTree(e).ToArray()));
        return e;
    }

    public void Delete(Entity e)
    {
        End();
        if (e.IsDestroyed) return;
        var before = Recording ? Scene.CaptureTree(e).ToArray() : null;
        string label = $"Borrar {e.Name}";
        Scene.Destroy(e);
        if (before != null) History.Push(new EntityCommand(Scene, label, before, Array.Empty<EntityState>()));
    }

    public Entity Duplicate(Entity e) => Create($"Duplicar {e.Name}", () => Scene.Instantiate(Scene.SerializePrefab(e), e.Parent));

    public void Begin(string label, Entity e)
    {
        End();
        if (!Recording) return;
        _label = label;
        _pendingId = e.Id;
        _pending = Scene.CaptureTree(e);
    }

    public void BeginEnvironment(string label)
    {
        End();
        if (!Recording) return;
        _label = label;
        _pendingEnvironment = EnvironmentJson();
    }

    public void End()
    {
        if (_pendingEnvironment is { } env)
        {
            _pendingEnvironment = null;
            string now = EnvironmentJson();
            if (Recording && now != env) History.Push(new EnvironmentCommand(this, _label, env, now));
        }
        if (_pending is not { } before) return;
        _pending = null;
        if (!Recording || Scene.FindById(_pendingId) is not { } e) return;
        Scene.UpdateTransforms();
        var after = Scene.CaptureTree(e);
        var same = after.Intersect(before).ToHashSet();
        var a = before.Where(s => !same.Contains(s)).ToArray();
        var b = after.Where(s => !same.Contains(s)).ToArray();
        if (a.Length > 0 || b.Length > 0) History.Push(new EntityCommand(Scene, _label, a, b));
    }

    public void Edit(string label, Entity e, Action action)
    {
        Begin(label, e);
        try { action(); }
        finally { End(); }
    }

    public void EditEnvironment(string label, Action action)
    {
        BeginEnvironment(label);
        try { action(); }
        finally { End(); }
    }

    public string? Undo() => Travel(true);

    public string? Redo() => Travel(false);

    string? Travel(bool back)
    {
        if (!Recording) return null;
        End();
        return back ? History.Undo() : History.Redo();
    }
}
