using System.Numerics;
using OneScript.Anim;
using OneScript.Core;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Editor;

public enum EditorMode { Edit, Play }

public enum ViewPreset { PC, Mobile16x9, Mobile20x9 }

public sealed class EditorUI : IEngineLayer
{
    const int TopBar = 38;
    const int LeftWidth = 250;
    const int RightWidth = 290;
    const int ConsoleHeight = 170;
    const int Row = 20;

    Engine _engine = null!;
    RenderTexture2D? _target;
    Rectangle _view, _area;
    string? _snapshot;
    int? _selectedId;

    float _hierarchyScroll, _explorerScroll;
    string _explorerDir = "";
    (string Name, string Rel, bool Dir)[] _entries = Array.Empty<(string, string, bool)>();
    double _entriesTime = -10;
    string _lastClick = "";
    double _lastClickTime;

    (string Text, LogLevel Level)[] _logs = Array.Empty<(string, LogLevel)>();
    long _logsVersion = -1;
    long _consoleFrom;
    float _consoleWidth;
    string _hierarchyTitle = "Jerarquia (0)";
    int _hierarchyCount = -1;
    string _explorerTitle = "Project/";
    readonly List<(string Text, int Style)> _inspector = new();
    double _inspectorTime = -10;
    Entity? _inspectorEntity;

    string _stats = "";
    double _statsTime;

    public EditorMode Mode { get; private set; } = EditorMode.Edit;
    public ViewPreset Preset = ViewPreset.PC;
    public EditorCamera Camera { get; } = new();
    public string ScenePath = "Scenes/main.scene.json";
    public Entity? Selected { get; private set; }
    public Rectangle Viewport => _view;

    public void OnAttach(Engine engine)
    {
        _engine = engine;
        Gui.Setup();
        Raylib.SetExitKey(KeyboardKey.Null);
        engine.CameraProvider = () => Mode == EditorMode.Edit || !_engine.Cameras.HasActive ? Camera.Camera : null;
        engine.Renderer.AddHook(RenderStage.Editor, DrawSceneOverlay);
        engine.Scene.EntityDestroyed += e =>
        {
            if (Selected == e) Selected = null;
        };
        engine.Input.TouchEnabled = false;
        engine.Input.Enabled = false;
    }

    public void Play()
    {
        if (Mode == EditorMode.Play) return;
        _snapshot = _engine.Scene.Serialize();
        _selectedId = Selected?.Id;
        Mode = EditorMode.Play;
        _engine.Input.Enabled = true;
        _engine.Input.TouchEnabled = true;
        _engine.SetSimulating(true);
    }

    public void Stop()
    {
        if (Mode != EditorMode.Play) return;
        _engine.SetSimulating(false);
        _engine.Scheduler.Clear();
        _engine.Events.Clear();
        _engine.Cameras.ResetEffects();
        _engine.Input.Enabled = false;
        _engine.Input.TouchEnabled = false;
        DebugDraw.Clear();
        Mode = EditorMode.Edit;
        if (_snapshot != null)
        {
            try { _engine.Scene.Load(_snapshot); }
            catch (Exception ex) { Log.Exception("No se pudo restaurar la escena", ex); }
        }
        _snapshot = null;
        Selected = _selectedId is { } id ? _engine.Scene.FindById(id) : null;
    }

    public void Select(Entity? e) => Selected = e;

    public string SaveScene(string? relative = null)
    {
        string rel = relative ?? ScenePath;
        string full = _engine.Paths.Resolve(rel, ".scene.json");
        if (Mode == EditorMode.Play && _snapshot != null) SceneManager.WriteAtomic(full, _snapshot);
        else _engine.Scene.SaveFile(full);
        ScenePath = _engine.Paths.Relative(full);
        Log.Info($"Escena guardada: {ScenePath}");
        return full;
    }

    public void LoadScene(string relative)
    {
        string full = _engine.Paths.Resolve(relative, ".scene.json");
        Stop();
        _engine.Scene.LoadFile(full);
        ScenePath = _engine.Paths.Relative(full);
        Selected = null;
    }

    public void OnFrameBegin(float dt)
    {
        Layout();
        var mouse = Raylib.GetMousePosition();
        bool hovered = Raylib.CheckCollisionPointRec(mouse, _view);
        Gui.Enabled = !Camera.IsLooking;

        if (Mode == EditorMode.Edit || !_engine.Cameras.HasActive) Camera.Update(dt, hovered);

        if (!Camera.IsLooking)
        {
            bool ctrl = Raylib.IsKeyDown(KeyboardKey.LeftControl) || Raylib.IsKeyDown(KeyboardKey.RightControl);
            if (Raylib.IsKeyPressed(KeyboardKey.F5)) TogglePlay();
            if (ctrl && Raylib.IsKeyPressed(KeyboardKey.S)) Try(() => SaveScene());
            if (Raylib.IsKeyPressed(KeyboardKey.F) && Selected != null && Mode == EditorMode.Edit) Camera.Focus(Bounds(Selected));
            if (Raylib.IsKeyPressed(KeyboardKey.Delete) && Selected != null && Mode == EditorMode.Edit) _engine.Scene.Destroy(Selected);
            if (Raylib.IsKeyPressed(KeyboardKey.Escape)) Selected = null;
        }

        if (Mode == EditorMode.Edit && hovered && !Camera.IsLooking && Raylib.IsMouseButtonPressed(MouseButton.Left))
            Selected = Pick(mouse);
    }

    void TogglePlay()
    {
        if (Mode == EditorMode.Play) Stop();
        else Play();
    }

    void Layout()
    {
        int w = Raylib.GetScreenWidth(), h = Raylib.GetScreenHeight();
        if (_target != null && (Raylib.IsWindowMinimized() || w < LeftWidth + RightWidth + 64 || h < TopBar + ConsoleHeight + 64)) return;
        _area = new Rectangle(LeftWidth, TopBar, Math.Max(64, w - LeftWidth - RightWidth), Math.Max(64, h - TopBar - ConsoleHeight));
        float aspect = Preset switch { ViewPreset.Mobile16x9 => 16f / 9f, ViewPreset.Mobile20x9 => 20f / 9f, _ => 0 };
        _view = _area;
        if (aspect > 0)
        {
            float vw = _area.Width, vh = _area.Height;
            if (vw / vh > aspect) vw = vh * aspect;
            else vh = vw / aspect;
            _view = new Rectangle(MathF.Round(_area.X + (_area.Width - vw) / 2), MathF.Round(_area.Y + (_area.Height - vh) / 2), MathF.Floor(vw), MathF.Floor(vh));
        }

        int tw = Math.Max(16, (int)_view.Width), th = Math.Max(16, (int)_view.Height);
        if (_target is not { } t || t.Texture.Width != tw || t.Texture.Height != th)
        {
            if (_target is { } old) Raylib.UnloadRenderTexture(old);
            _target = Raylib.LoadRenderTexture(tw, th);
        }
        _engine.ViewportTarget = _target;
        _engine.ViewportRect = _view;
    }

    Entity? Pick(Vector2 mouse)
    {
        var ray = Raylib.GetScreenToWorldRayEx(mouse - new Vector2(_view.X, _view.Y), _engine.CurrentCamera, (int)_view.Width, (int)_view.Height);
        Entity? best = null;
        float bestDist = float.MaxValue;
        var list = _engine.Scene.Entities;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (!e.ActiveInHierarchy) continue;
            if (e.GetComponent<MeshRenderer>() == null && e.GetComponent<Collider>() == null && e.GetComponent<CameraComponent>() == null) continue;
            if (MathUtil.RayBox(ray.Position, ray.Direction, Bounds(e), out float d) && d < bestDist)
            {
                bestDist = d;
                best = e;
            }
        }
        return best;
    }

    static BoundingBox Bounds(Entity e)
    {
        if (e.GetComponent<MeshRenderer>() is { Asset: { } a })
            return MathUtil.TransformBounds(a.Bounds, a.BaseTransform * e.WorldMatrix);
        if (e.GetComponent<Collider>() is { } c) return c.WorldBounds;
        var p = e.WorldPosition;
        return new BoundingBox(p - new Vector3(0.25f), p + new Vector3(0.25f));
    }

    public bool HideOverlayOnce;

    void DrawSceneOverlay(RenderContext ctx)
    {
        if (HideOverlayOnce)
        {
            HideOverlayOnce = false;
            return;
        }
        if (Mode == EditorMode.Edit) Raylib.DrawGrid(40, 1f);

        var list = _engine.Scene.Entities;
        for (int i = 0; i < list.Count; i++)
        {
            var cam = list[i].GetComponent<CameraComponent>();
            if (cam == null || Mode == EditorMode.Play) continue;
            var p = list[i].WorldPosition;
            Raylib.DrawCubeWiresV(p, new Vector3(0.4f, 0.3f, 0.5f), Gui.Accent);
            Raylib.DrawLine3D(p, p + list[i].Forward * 1.2f, Gui.Accent);
        }

        if (Selected is not { IsDestroyed: false } s) return;
        Raylib.DrawBoundingBox(Bounds(s), new Color(255, 214, 64, 255));
        var o = s.WorldPosition;
        var m = s.WorldMatrix;
        Raylib.DrawLine3D(o, o + Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, m)), Color.Red);
        Raylib.DrawLine3D(o, o + Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, m)), Color.Green);
        Raylib.DrawLine3D(o, o + Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, m)), Color.Blue);
    }

    public void OnDrawScreen()
    {
        int w = Raylib.GetScreenWidth(), h = Raylib.GetScreenHeight();
        Raylib.DrawRectangleRec(_area, Gui.Background);
        if (_target is { } rt)
            Raylib.DrawTexturePro(rt.Texture, new Rectangle(0, 0, rt.Texture.Width, -rt.Texture.Height), _view, Vector2.Zero, 0, Color.White);
        Raylib.DrawRectangleLinesEx(_view, Mode == EditorMode.Play ? 2 : 1, Mode == EditorMode.Play ? Gui.Play : Gui.Border);

        DrawTopBar(w);
        DrawHierarchy(new Rectangle(0, TopBar, LeftWidth, (h - TopBar) * 0.55f));
        DrawExplorer(new Rectangle(0, TopBar + (h - TopBar) * 0.55f, LeftWidth, (h - TopBar) * 0.45f));
        DrawInspector(new Rectangle(w - RightWidth, TopBar, RightWidth, h - TopBar));
        DrawConsole(new Rectangle(LeftWidth, h - ConsoleHeight, Math.Max(64, w - LeftWidth - RightWidth), ConsoleHeight));

        if (Mode == EditorMode.Edit)
            Gui.Label("Clic der + WASD/QE mover | Shift rapido | Rueda | F enfocar | Supr borrar | F5 Play | Ctrl+S guardar",
                _view.X + 8, _view.Y + _view.Height - 20, new Color(255, 255, 255, 170), 14);
    }

    void DrawTopBar(int width)
    {
        Raylib.DrawRectangle(0, 0, width, TopBar, Gui.Panel);
        Raylib.DrawLine(0, TopBar - 1, width, TopBar - 1, Gui.Border);
        Gui.Label("OneScript", 12, 11, Gui.Accent, 18);

        float x = 120;
        bool playing = Mode == EditorMode.Play;
        if (Gui.Button(new Rectangle(x, 5, 90, 28), playing ? "Stop" : "Play", true, playing ? Gui.Stop : Gui.Play)) TogglePlay();
        x += 98;
        if (Gui.Button(new Rectangle(x, 5, 110, 28), "Gizmos", DebugDraw.Enabled)) DebugDraw.Enabled = !DebugDraw.Enabled;
        x += 124;
        if (Gui.Button(new Rectangle(x, 5, 56, 28), "PC", Preset == ViewPreset.PC)) Preset = ViewPreset.PC;
        x += 60;
        if (Gui.Button(new Rectangle(x, 5, 64, 28), "16:9", Preset == ViewPreset.Mobile16x9)) Preset = ViewPreset.Mobile16x9;
        x += 68;
        if (Gui.Button(new Rectangle(x, 5, 64, 28), "20:9", Preset == ViewPreset.Mobile20x9)) Preset = ViewPreset.Mobile20x9;
        x += 80;
        if (Gui.Button(new Rectangle(x, 5, 90, 28), "Guardar")) Try(() => SaveScene());

        if (Raylib.GetTime() - _statsTime > 0.25)
        {
            _statsTime = Raylib.GetTime();
            var r = _engine.Renderer;
            _stats = $"{(playing ? "PLAY" : "EDIT")}  |  FPS {_engine.Fps}  |  {_engine.FrameTimeMs:0.0} ms  |  DC {r.DrawCalls}  |  Vis {r.Visible}/{r.Visible + r.Culled}  |  Ent {_engine.Scene.Count}";
        }
        int sw = Raylib.MeasureText(_stats, Gui.FontSize);
        Gui.Label(_stats, width - sw - 12, 11, Gui.Dim);
    }

    void DrawHierarchy(Rectangle r)
    {
        if (_hierarchyCount != _engine.Scene.Count)
        {
            _hierarchyCount = _engine.Scene.Count;
            _hierarchyTitle = $"Jerarquia ({_hierarchyCount})";
        }
        Gui.PanelBox(r, _hierarchyTitle);
        var content = new Rectangle(r.X + 1, r.Y + 25, r.Width - 2, r.Height - 26);
        if (Gui.Hovered(content)) _hierarchyScroll = MathF.Max(0, _hierarchyScroll - Raylib.GetMouseWheelMove() * Row * 3);

        Raylib.BeginScissorMode((int)content.X, (int)content.Y, (int)content.Width, (int)content.Height);
        float y = content.Y + 2 - _hierarchyScroll;
        var list = _engine.Scene.Entities;
        for (int i = 0; i < list.Count; i++)
            if (list[i].Parent == null) y = DrawEntityRow(list[i], 0, content, y);
        Raylib.EndScissorMode();

        if (_engine.Scene.Count == 0) Gui.Label("Escena vacia", content.X + 10, content.Y + 8, Gui.Dim);
        float total = y + _hierarchyScroll - content.Y;
        if (total < content.Height) _hierarchyScroll = 0;
    }

    float DrawEntityRow(Entity e, int depth, Rectangle content, float y)
    {
        var row = new Rectangle(content.X + 2, y, content.Width - 4, Row);
        if (y + Row >= content.Y && y <= content.Y + content.Height)
        {
            bool sel = Selected == e;
            if (sel) Raylib.DrawRectangleRec(row, Gui.Selected);
            else if (Gui.Hovered(row) && Gui.Hovered(content)) Raylib.DrawRectangleRec(row, Gui.Hover);
            var color = e.Active ? Gui.Text : Gui.Dim;
            float indent = row.X + 6 + depth * 14;
            if (e.Children.Count > 0) Gui.Label("v", indent, y + 2, Gui.Dim);
            Gui.Label(Gui.Fit(e.Name, row.Width - 24 - depth * 14), indent + 14, y + 2, color);
            if (Gui.Clicked(row) && Gui.Hovered(content))
            {
                Selected = e;
                if (Raylib.GetTime() - _lastClickTime < 0.35 && _lastClick == "e:" + e.Id) Camera.Focus(Bounds(e));
                _lastClick = "e:" + e.Id;
                _lastClickTime = Raylib.GetTime();
            }
        }
        y += Row;
        for (int i = 0; i < e.Children.Count; i++) y = DrawEntityRow(e.Children[i], depth + 1, content, y);
        return y;
    }

    void DrawExplorer(Rectangle r)
    {
        if (Raylib.GetTime() - _entriesTime > 1.5) RefreshEntries();
        Gui.PanelBox(r, _explorerTitle);
        var content = new Rectangle(r.X + 1, r.Y + 25, r.Width - 2, r.Height - 26);
        if (Gui.Hovered(content)) _explorerScroll = MathF.Max(0, _explorerScroll - Raylib.GetMouseWheelMove() * Row * 3);

        Raylib.BeginScissorMode((int)content.X, (int)content.Y, (int)content.Width, (int)content.Height);
        float y = content.Y + 2 - _explorerScroll;
        foreach (var entry in _entries)
        {
            var row = new Rectangle(content.X + 2, y, content.Width - 4, Row);
            if (y + Row >= content.Y && y <= content.Y + content.Height)
            {
                bool hover = Gui.Hovered(row) && Gui.Hovered(content);
                if (hover) Raylib.DrawRectangleRec(row, Gui.Hover);
                if (entry.Dir) Gui.Label("+", row.X + 6, y + 2, Gui.Accent);
                Gui.Label(Gui.Fit(entry.Name, row.Width - 30), row.X + 22, y + 2, entry.Dir ? Gui.Accent : Gui.Text);
                if (hover && Raylib.IsMouseButtonPressed(MouseButton.Left))
                {
                    bool dbl = Raylib.GetTime() - _lastClickTime < 0.35 && _lastClick == "f:" + entry.Rel;
                    _lastClick = "f:" + entry.Rel;
                    _lastClickTime = Raylib.GetTime();
                    if (entry.Dir) Navigate(entry.Rel);
                    else if (dbl) Try(() => OpenFile(entry.Rel));
                }
            }
            y += Row;
        }
        Raylib.EndScissorMode();
    }

    void Navigate(string rel)
    {
        _explorerDir = rel;
        _explorerScroll = 0;
        RefreshEntries();
    }

    void RefreshEntries()
    {
        _entriesTime = Raylib.GetTime();
        try
        {
            string full = _explorerDir.Length == 0 ? _engine.Paths.Root : _engine.Paths.Resolve(_explorerDir);
            if (!Directory.Exists(full))
            {
                _explorerDir = "";
                full = _engine.Paths.Root;
            }
            var list = new List<(string, string, bool)>();
            if (_explorerDir.Length > 0)
            {
                string parent = Path.GetDirectoryName(_explorerDir.Replace('/', Path.DirectorySeparatorChar))?.Replace('\\', '/') ?? "";
                list.Add(("..", parent, true));
            }
            foreach (var d in Directory.GetDirectories(full).OrderBy(x => x))
                list.Add((Path.GetFileName(d), _engine.Paths.Relative(d), true));
            foreach (var f in Directory.GetFiles(full).OrderBy(x => x))
                if (!f.EndsWith(".tmp")) list.Add((Path.GetFileName(f), _engine.Paths.Relative(f), false));
            _entries = list.ToArray();
            _explorerTitle = Gui.Fit("Project/" + _explorerDir, LeftWidth - 16);
        }
        catch (Exception ex)
        {
            Log.Exception("Explorador", ex);
            _explorerDir = "";
        }
    }

    void OpenFile(string rel)
    {
        if (rel.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase))
        {
            LoadScene(rel);
            return;
        }
        var spot = Camera.Position + Camera.Forward * 6f;
        if (rel.EndsWith(".prefab.json", StringComparison.OrdinalIgnoreCase))
        {
            Stop();
            Selected = _engine.Scene.InstantiateFile(_engine.Paths.Resolve(rel, ".prefab.json"), null, spot);
            return;
        }
        if (AssetCache.ModelExtensions.Any(x => rel.EndsWith(x, StringComparison.OrdinalIgnoreCase)))
        {
            Stop();
            var e = _engine.Scene.Create(Path.GetFileNameWithoutExtension(rel));
            e.Position = spot;
            try { e.AddComponent(new MeshRenderer { Source = rel }); }
            catch
            {
                _engine.Scene.Destroy(e);
                throw;
            }
            Selected = e;
            return;
        }
        Log.Info($"Sin accion para {rel}");
    }

    void DrawInspector(Rectangle r)
    {
        Gui.PanelBox(r, "Inspector");
        float x = r.X + 10, y = r.Y + 32, width = r.Width - 20;
        if (Selected is not { IsDestroyed: false } e)
        {
            Gui.Label("Nada seleccionado", x, y, Gui.Dim);
            Gui.Label($"Escena: {_engine.Scene.Name}", x, y + 28, Gui.Dim);
            Gui.Label(Gui.Fit($"Archivo: {ScenePath}", width), x, y + 48, Gui.Dim);
            return;
        }

        if (_inspectorEntity != e || Raylib.GetTime() - _inspectorTime > 0.2)
        {
            _inspectorEntity = e;
            _inspectorTime = Raylib.GetTime();
            BuildInspector(e, width);
        }

        foreach (var (text, style) in _inspector)
        {
            switch (style)
            {
                case 0:
                    Gui.Label(text, x, y, Gui.Text, 20);
                    y += 26;
                    break;
                case 1:
                    Gui.Label(text, x, y, Gui.Dim);
                    y += 21;
                    break;
                case 2:
                    Raylib.DrawRectangle((int)x - 4, (int)y, (int)width + 8, 22, Gui.Header);
                    Gui.Label(text, x + 2, y + 3, Gui.Accent);
                    y += 28;
                    break;
                case 3:
                    Gui.Label(text, x + 6, y, Gui.Text, 14);
                    y += 18;
                    break;
                case 4:
                    y += 6;
                    break;
                case 9:
                    if (Gui.Button(new Rectangle(x, y, 86, 24), e.Active ? "Activo" : "Inactivo", e.Active)) e.Active = !e.Active;
                    if (Gui.Button(new Rectangle(x + 92, y, 86, 24), "Enfocar")) Camera.Focus(Bounds(e));
                    if (Mode == EditorMode.Edit && Gui.Button(new Rectangle(x + 184, y, 86, 24), "Borrar", true, Gui.Stop))
                    {
                        _engine.Scene.Destroy(e);
                        return;
                    }
                    y += 34;
                    break;
            }
            if (y > r.Y + r.Height - 20) break;
        }
    }

    void BuildInspector(Entity e, float width)
    {
        _inspector.Clear();
        _inspector.Add((Gui.Fit(e.Name, width, 20), 0));
        _inspector.Add((Gui.Fit($"id {e.Id}   capa {e.Layer}   tag '{e.Tag}'", width), 1));
        if (e.Parent != null) _inspector.Add((Gui.Fit($"padre: {e.Parent.Name}", width), 1));
        _inspector.Add(("", 9));
        _inspector.Add(("Transform", 2));
        _inspector.Add((Vec("Pos  ", e.Position), 3));
        _inspector.Add((Vec("Rot  ", e.EulerAngles), 3));
        _inspector.Add((Vec("Esc  ", e.Scale), 3));
        _inspector.Add((Vec("Mundo", e.WorldPosition), 3));
        _inspector.Add(("", 4));
        foreach (var c in e.Components)
        {
            _inspector.Add((c.TypeName + (c.Enabled ? "" : " (off)"), 2));
            foreach (var line in Describe(c)) _inspector.Add((Gui.Fit(line, width - 6, 14), 3));
            _inspector.Add(("", 4));
        }
    }

    static string Vec(string label, Vector3 v) => $"{label}  {v.X,7:0.00} {v.Y,7:0.00} {v.Z,7:0.00}";

    static IEnumerable<string> Describe(Component c)
    {
        switch (c)
        {
            case MeshRenderer m:
                yield return $"source: {m.Source}";
                yield return $"color: {JsonUtil.ToHex(m.Color)}  visible: {m.Visible}";
                if (m.Asset != null) yield return $"mallas: {m.Asset.MeshCount}";
                yield return $"shading: {m.Shading}  outline: {m.Outline:0.000}";
                break;
            case UniversalRig rig:
                yield return $"shading: {rig.Shading}  outline: {rig.Outline:0.000}";
                yield return $"huesos: {RigLayout.Bones.Length}  sockets: {RigLayout.Sockets.Length}";
                break;
            case RigBone rb:
                yield return $"hueso: {rb.Bone}  tipo: {rb.Kind}";
                break;
            case AnimPlayer ap:
                yield return $"clip: {ap.Current}  t: {ap.Time:0.00}  peso: {ap.Weight:0.00}";
                yield return $"velocidad: {ap.MeasuredSpeed:0.00}";
                break;
            case Collider col:
                yield return $"forma: {col.Shape}  trigger: {col.IsTrigger}";
                yield return col.Shape switch
                {
                    ColliderShape.Sphere => $"radio: {col.Radius:0.00}",
                    ColliderShape.Capsule => $"radio: {col.Radius:0.00}  alto: {col.Height:0.00}",
                    _ => $"tam: {col.Size.X:0.00} {col.Size.Y:0.00} {col.Size.Z:0.00}"
                };
                break;
            case CameraComponent cam:
                yield return $"modo: {cam.Mode}  prioridad: {cam.Priority}";
                yield return $"fov: {cam.Fov:0}  objetivo: {(cam.Target.Length > 0 ? cam.Target : "-")}";
                break;
        }
    }

    void DrawConsole(Rectangle r)
    {
        long last = Log.LastId;
        if (last != _logsVersion || r.Width != _consoleWidth)
        {
            _logsVersion = last;
            _consoleWidth = r.Width;
            _logs = Log.Since(_consoleFrom, null, 7)
                .Select(e => (Gui.Fit($"{e.Time:HH:mm:ss}  {e.Message}", r.Width - 20, 14), e.Level))
                .ToArray();
        }
        Gui.PanelBox(r, "Consola");
        if (Gui.Button(new Rectangle(r.X + r.Width - 80, r.Y + 2, 74, 20), "Limpiar"))
        {
            _consoleFrom = Log.LastId;
            _logsVersion = -1;
        }
        float y = r.Y + 30;
        foreach (var (text, level) in _logs)
        {
            var color = level switch { LogLevel.Error => Gui.Error, LogLevel.Warn => Gui.Warn, _ => Gui.Text };
            Gui.Label(text, r.X + 10, y, color, 14);
            y += 19;
        }
    }

    static void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) { Log.Exception("Editor", ex); }
    }

    public void OnShutdown()
    {
        if (_target is { } t) Raylib.UnloadRenderTexture(t);
        _target = null;
        _engine.ViewportTarget = null;
    }
}
