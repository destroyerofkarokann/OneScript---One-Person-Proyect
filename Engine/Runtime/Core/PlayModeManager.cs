using System.Numerics;
using System.Text.Json;
using OneScript.Graphics;

namespace OneScript.Core;

public sealed class PlayModeManager
{
    readonly Engine _engine;
    string? _canvas;
    int _nextId;
    float _timeScale;
    Vector3 _gravity;
    bool _physics;

    public PlayModeManager(Engine engine) => _engine = engine;

    public bool Playing { get; private set; }
    public bool Restoring { get; private set; }
    public bool Paused => Playing && _engine.Paused;
    public string? Snapshot { get; private set; }

    public bool Play()
    {
        if (Playing) return false;
        Snapshot = _engine.Scene.Serialize();
        _canvas = _engine.Canvas.Serialize();
        _nextId = _engine.Scene.NextId;
        _timeScale = _engine.TimeScale;
        _gravity = _engine.Physics.Gravity;
        _physics = _engine.Physics.Enabled;
        Playing = true;
        _engine.SetSimulating(true);
        return true;
    }

    public void TogglePause()
    {
        if (Playing) _engine.SetPaused(!_engine.Paused);
    }

    public void Step(int frames = 1)
    {
        if (!Playing) return;
        if (!_engine.Paused) _engine.SetPaused(true);
        _engine.StepFrames(frames);
    }

    public bool Stop()
    {
        if (!Playing) return false;
        _engine.SetSimulating(false);
        _engine.Scheduler.Clear();
        _engine.Events.Clear();
        _engine.Cameras.ResetEffects();
        _engine.ClearHitStop();
        _engine.TimeScale = _timeScale;
        _engine.Physics.Gravity = _gravity;
        _engine.Physics.Enabled = _physics;
        DebugDraw.Clear();
        Playing = false;
        Restoring = true;
        try
        {
            if (Snapshot != null) _engine.Scene.Load(Snapshot, false);
            _engine.Scene.NextId = _nextId;
            if (_canvas != null)
            {
                using var doc = JsonDocument.Parse(_canvas);
                _engine.Canvas.Load(doc.RootElement);
            }
        }
        catch (Exception ex) { Log.Exception("No se pudo restaurar la escena", ex); }
        finally
        {
            Restoring = false;
            Snapshot = _canvas = null;
        }
        return true;
    }
}
