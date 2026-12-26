using System.Numerics;
using OneScript.Core;
using OneScript.Graphics;
using OneScript.Scripting;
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

    Engine _engine = null!;
    RenderTexture2D? _target;
    Rectangle _view, _area;
    int? _selectedId;
    bool _viewVisible = true;
    Rectangle _codeRect, _tabRect;

    HierarchyPanel _hierarchy = null!;
    ExplorerPanel _explorer = null!;
    InspectorPanel _inspector = null!;
    ConsolePanel _console = null!;

    string _stats = "";
    double _statsTime;

    public EditorUI(ScriptHost? scripts = null) => Scripts = scripts;

    public ScriptHost? Scripts { get; }
    public SceneEdits Edits { get; private set; } = null!;
    public CodeEditorPanel Code { get; private set; } = null!;
    public EditorMode Mode => _engine?.PlayMode.Playing == true ? EditorMode.Play : EditorMode.Edit;
    public ViewPreset Preset = ViewPreset.PC;
    public EditorCamera Camera { get; } = new();
    public TransformGizmo Gizmo { get; } = new();
    public string ScenePath = "Scenes/main.scene.json";
    public Entity? Selected { get; private set; }
    public Rectangle Viewport => _view;

    public void OnAttach(Engine engine)
    {
        _engine = engine;
        Gui.Setup();
        Edits = new SceneEdits(engine);
        Code = new CodeEditorPanel(engine, Scripts);
        _hierarchy = new HierarchyPanel(this, engine);
        _explorer = new ExplorerPanel(this, engine);
        _inspector = new InspectorPanel(this, engine);
        _console = new ConsolePanel(this);
        Raylib.SetExitKey(KeyboardKey.Null);
        engine.CameraProvider = () => Mode == EditorMode.Edit || !_engine.Cameras.HasActive ? Camera.Camera : null;
        engine.Renderer.AddHook(RenderStage.Editor, DrawSceneOverlay);
        engine.Scene.EntityDestroyed += e =>
        {
            if (Selected == e) Selected = null;
        };
        engine.Scene.Cleared += () =>
        {
            if (!engine.PlayMode.Playing && !engine.PlayMode.Restoring) Edits.History.Clear();
        };
        engine.Input.TouchEnabled = false;
        engine.Input.Enabled = false;
    }

    public void Play()
    {
        if (Mode == EditorMode.Play) return;
        Gui.CommitFocus();
        CancelGizmo();
        Edits.End();
        _selectedId = Selected?.Id;
        _engine.PlayMode.Play();
        _engine.Input.Enabled = true;
        _engine.Input.TouchEnabled = true;
    }

    public void Stop()
    {
        if (Mode != EditorMode.Play) return;
        Gui.CommitFocus();
        _engine.Input.Enabled = false;
        _engine.Input.TouchEnabled = false;
        _engine.PlayMode.Stop();
        Selected = _selectedId is { } id ? _engine.Scene.FindById(id) : null;
        _inspector.Invalidate();
    }

    public void Select(Entity? e) => Select(e, true);

    public void Select(Entity? e, bool reveal)
    {
        EndGizmo();
        Selected = e;
        if (reveal) _hierarchy.Reveal(e);
    }

    void EndGizmo()
    {
        if (!Gizmo.Dragging) return;
        Gizmo.End();
        Edits.End();
    }

    void CancelGizmo()
    {
        if (!Gizmo.Dragging) return;
        Gizmo.Cancel();
        Edits.End();
    }

    public Vector3 SpawnPoint => Camera.Position + Camera.Forward * 6f;

    public Vector3 GroundPoint
    {
        get
        {
            var f = Camera.Forward;
            float distance = f.Y < -0.01f ? -Camera.Position.Y / f.Y : -1;
            var p = distance is > 0 and < 60 ? Camera.Position + f * distance : SpawnPoint;
            return new Vector3(MathF.Round(p.X, 2), distance is > 0 and < 60 ? 0 : MathF.Round(p.Y, 2), MathF.Round(p.Z, 2));
        }
    }

    public void FocusSelected()
    {
        if (Selected is { IsDestroyed: false } e) Camera.Focus(Bounds(e));
    }

    public void DeleteSelected()
    {
        if (Selected is not { IsDestroyed: false } e) return;
        EndGizmo();
        Edits.Delete(e);
    }

    public void DuplicateSelected()
    {
        if (Selected is not { IsDestroyed: false } e) return;
        EndGizmo();
        Select(Edits.Duplicate(e));
    }

    public string? Undo() => Travel(true);

    public string? Redo() => Travel(false);

    string? Travel(bool back)
    {
        if (Mode == EditorMode.Play) return null;
        EndGizmo();
        string? label = back ? Edits.Undo() : Edits.Redo();
        _inspector.Invalidate();
        return label;
    }

    public void OpenAt(string file, int line)
    {
        if (Path.IsPathRooted(file)) file = _engine.Paths.Relative(file);
        Code.Open(file, line);
    }

    public string SaveScene(string? relative = null)
    {
        string rel = relative ?? ScenePath;
        string full = _engine.Paths.Resolve(rel, ".scene.json");
        if (Mode == EditorMode.Play && _engine.PlayMode.Snapshot is { } snapshot) SceneManager.WriteAtomic(full, snapshot);
        else _engine.Scene.SaveFile(full);
        ScenePath = _engine.Paths.Relative(full);
        Edits.History.MarkSaved();
        Log.Info($"Escena guardada: {ScenePath}");
        return full;
    }

    public void RequestLoad(string relative)
    {
        if (!Edits.History.Dirty)
        {
            LoadScene(relative);
            return;
        }
        Gui.Open(new MenuPopup(Gui.Mouse.X, Gui.Mouse.Y + 8, 230, new[]
        {
            new MenuItem("Guardar la actual y abrir", () => Try(() =>
            {
                SaveScene();
                LoadScene(relative);
            })),
            new MenuItem("Abrir sin guardar", () => Try(() => LoadScene(relative))),
            new MenuItem("Cancelar", () => { })
        }));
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
        bool hovered = _viewVisible && !Gui.HasPopup && Raylib.CheckCollisionPointRec(mouse, _view);
        Gui.Enabled = !Camera.IsLooking;
        _explorer.Update();

        bool typing = Gui.WantsKeyboard;
        if (Mode == EditorMode.Play) _engine.Input.Enabled = !typing;
        if (Mode == EditorMode.Edit || !_engine.Cameras.HasActive) Camera.Update(dt, hovered && !Gizmo.Dragging, _view.Height);

        if (!Camera.IsLooking)
        {
            if (Raylib.IsKeyPressed(KeyboardKey.F5)) TogglePlay();
            if (Raylib.IsKeyPressed(KeyboardKey.F6)) Try(_engine.PlayMode.TogglePause);
            if (Raylib.IsKeyPressed(KeyboardKey.F10)) Try(() => _engine.PlayMode.Step());
            if (Gui.Ctrl && Raylib.IsKeyPressed(KeyboardKey.S))
            {
                if (Gui.CodeFocus) Try(Code.SaveActive);
                else
                {
                    Gui.CommitFocus();
                    Try(() => SaveScene());
                }
            }
            if (!typing) Shortcuts();
        }
        Code.Update();

        if (Mode == EditorMode.Edit) UpdateGizmo(mouse, hovered && !Raylib.CheckCollisionPointRec(mouse, ToolBar));
    }

    void Shortcuts()
    {
        if (Raylib.IsKeyPressed(KeyboardKey.Escape))
        {
            if (Gizmo.Dragging) CancelGizmo();
            else if (Mode == EditorMode.Edit) Selected = null;
        }
        if (Mode != EditorMode.Edit) return;
        if (Gui.Ctrl)
        {
            if (Gui.Pressed(KeyboardKey.Z)) Try(() => { if (Gui.Shift) Redo(); else Undo(); });
            if (Gui.Pressed(KeyboardKey.Y)) Try(() => Redo());
            if (Raylib.IsKeyPressed(KeyboardKey.D)) Try(DuplicateSelected);
            return;
        }
        if (Raylib.IsKeyPressed(KeyboardKey.F)) FocusSelected();
        if (Raylib.IsKeyPressed(KeyboardKey.Delete)) Try(DeleteSelected);
        if (Raylib.IsKeyPressed(KeyboardKey.F2) && Selected is { IsDestroyed: false } e) _hierarchy.StartRename(e);
        if (Gizmo.Dragging) return;
        if (Raylib.IsKeyPressed(KeyboardKey.W)) Gizmo.Mode = GizmoMode.Move;
        if (Raylib.IsKeyPressed(KeyboardKey.E)) Gizmo.Mode = GizmoMode.Rotate;
        if (Raylib.IsKeyPressed(KeyboardKey.R)) Gizmo.Mode = GizmoMode.Scale;
    }

    void UpdateGizmo(Vector2 mouse, bool usable)
    {
        var ray = Raylib.GetScreenToWorldRayEx(mouse - new Vector2(_view.X, _view.Y), Camera.Camera, (int)_view.Width, (int)_view.Height);
        if (Gizmo.Dragging)
        {
            if (!Raylib.IsMouseButtonDown(MouseButton.Left) || Selected is not { IsDestroyed: false }) EndGizmo();
            else Gizmo.Drag(ray, Camera.Camera, Raylib.IsKeyDown(KeyboardKey.LeftControl) || Raylib.IsKeyDown(KeyboardKey.RightControl));
            return;
        }
        Gizmo.ClearHover();
        if (!usable || Camera.IsLooking) return;
        bool click = Raylib.IsMouseButtonPressed(MouseButton.Left);
        if (Selected is { IsDestroyed: false } s)
        {
            Gizmo.Hover(ray, Camera.Camera, s);
            if (click && Gizmo.Begin(ray, Camera.Camera, s))
            {
                Gui.CommitFocus();
                Gui.CodeFocus = false;
                Edits.Begin($"{Gizmo.Mode switch { GizmoMode.Move => "Mover", GizmoMode.Rotate => "Rotar", _ => "Escalar" }} {s.Name}", s);
                return;
            }
        }
        if (!click) return;
        Gui.CodeFocus = false;
        Select(Pick(mouse));
    }

    Rectangle ToolBar => new(_view.X + 8, _view.Y + 8, Mode == EditorMode.Edit ? 442 : 104, 26);

    void DrawToolBar()
    {
        var bar = ToolBar;
        float x = bar.X;
        if (Mode == EditorMode.Edit)
        {
            if (Gui.Button(new Rectangle(x, bar.Y, 80, 26), "W Mover", Gizmo.Mode == GizmoMode.Move)) Gizmo.Mode = GizmoMode.Move;
            x += 84;
            if (Gui.Button(new Rectangle(x, bar.Y, 80, 26), "E Rotar", Gizmo.Mode == GizmoMode.Rotate)) Gizmo.Mode = GizmoMode.Rotate;
            x += 84;
            if (Gui.Button(new Rectangle(x, bar.Y, 84, 26), "R Escalar", Gizmo.Mode == GizmoMode.Scale)) Gizmo.Mode = GizmoMode.Scale;
            x += 88;
            if (Gui.Button(new Rectangle(x, bar.Y, 74, 26), Gizmo.Local ? "Local" : "Global", Gizmo.Local)) Gizmo.Local = !Gizmo.Local;
            x += 82;
        }
        if (x + 104 > _view.X + _view.Width) return;
        bool mobile = _engine.Input.Platform == PlatformMode.Mobile;
        if (Gui.Button(new Rectangle(x, bar.Y, 104, 26), mobile ? "Tactil: SI" : "Tactil: NO", mobile))
            _engine.Input.Platform = mobile ? PlatformMode.PC : PlatformMode.Mobile;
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
        bool tabs = Code.Documents.Count > 0;
        _tabRect = new Rectangle(_area.X, _area.Y, _area.Width, CodeEditorPanel.TabHeight);
        if (tabs) _area = new Rectangle(_area.X, _area.Y + CodeEditorPanel.TabHeight, _area.Width, _area.Height - CodeEditorPanel.TabHeight);
        _codeRect = _area;
        _viewVisible = !Code.Visible || Code.Split;
        if (Code.Visible && Code.Split)
        {
            float half = MathF.Floor(_area.Width / 2);
            _codeRect = new Rectangle(_area.X + half, _area.Y, _area.Width - half, _area.Height);
            _area = new Rectangle(_area.X, _area.Y, half - 2, _area.Height);
        }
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
            if (e.GetComponent<MeshRenderer>() == null && e.GetComponent<Collider>() == null && e.GetComponent<CameraComponent>() == null && e.GetComponent<LightComponent>() == null) continue;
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
            if (Mode == EditorMode.Play) break;
            var p = list[i].WorldPosition;
            if (list[i].GetComponent<LightComponent>() is { } light)
            {
                Raylib.DrawSphereWires(p, 0.18f, 6, 8, light.Color);
                if (light.Type != LightType.Point) Raylib.DrawLine3D(p, p + list[i].Forward * 1.5f, light.Color);
                if (Selected == list[i] && light.Type != LightType.Directional) Raylib.DrawSphereWires(p, light.Range, 10, 14, new Color(light.Color.R, light.Color.G, light.Color.B, (byte)70));
            }
            if (list[i].GetComponent<CameraComponent>() == null) continue;
            Raylib.DrawCubeWiresV(p, new Vector3(0.4f, 0.3f, 0.5f), Gui.Accent);
            Raylib.DrawLine3D(p, p + list[i].Forward * 1.2f, Gui.Accent);
        }

        if (Selected is not { IsDestroyed: false } s) return;
        Raylib.DrawBoundingBox(Bounds(s), new Color(255, 214, 64, 255));
        if (Mode == EditorMode.Edit) Gizmo.Draw(Camera.Camera, s);
    }

    public void OnDrawScreen()
    {
        int w = Raylib.GetScreenWidth(), h = Raylib.GetScreenHeight();
        Gui.BeginFrame();
        if (_viewVisible)
        {
            Raylib.DrawRectangleRec(_area, Gui.Background);
            if (_target is { } rt)
                Raylib.DrawTexturePro(rt.Texture, new Rectangle(0, 0, rt.Texture.Width, -rt.Texture.Height), _view, Vector2.Zero, 0, Color.White);
            Raylib.DrawRectangleLinesEx(_view, Mode == EditorMode.Play ? 2 : 1, _engine.PlayMode.Paused ? Gui.Warn : Mode == EditorMode.Play ? Gui.Play : Gui.Border);
            DrawToolBar();
            if (Mode == EditorMode.Edit)
                Gui.Label(Gui.Fit("Clic der+WASD/QE volar | Clic central orbitar (+Shift paneo) | Rueda zoom | F enfocar | Ctrl snap | F5 Play", _view.Width - 16, 14),
                    _view.X + 8, _view.Y + _view.Height - 20, new Color(255, 255, 255, 170), 14);
        }

        DrawTopBar(w);
        _hierarchy.Draw(new Rectangle(0, TopBar, LeftWidth, (h - TopBar) * 0.55f));
        _explorer.Draw(new Rectangle(0, TopBar + (h - TopBar) * 0.55f, LeftWidth, (h - TopBar) * 0.45f));
        _inspector.Draw(new Rectangle(w - RightWidth, TopBar, RightWidth, h - TopBar));
        _console.Draw(new Rectangle(LeftWidth, h - ConsoleHeight, Math.Max(64, w - LeftWidth - RightWidth), ConsoleHeight));
        if (Code.Visible) Code.Draw(_codeRect);
        if (Code.Documents.Count > 0) Code.DrawTabs(_tabRect);
        Gui.EndFrame();
    }

    void DrawTopBar(int width)
    {
        Raylib.DrawRectangle(0, 0, width, TopBar, Gui.Panel);
        Raylib.DrawLine(0, TopBar - 1, width, TopBar - 1, Gui.Border);
        Gui.Label("OneScript", 12, 11, Gui.Accent, 18);

        float x = 112;
        bool Button(string label, float size, bool active = false, Color? color = null, bool enabled = true)
        {
            bool hit = Gui.Button(new Rectangle(x, 5, size, 28), label, active, color, enabled);
            x += size + 4;
            return hit;
        }

        bool playing = Mode == EditorMode.Play, paused = _engine.PlayMode.Paused;
        if (Button("Play", 50, playing, Gui.Play, !playing)) Play();
        if (Button("Pause", 58, paused, Gui.Warn, playing)) Try(_engine.PlayMode.TogglePause);
        if (Button("Step", 50, enabled: playing)) Try(() => _engine.PlayMode.Step());
        if (Button("Stop", 50, playing, Gui.Stop, playing)) Stop();
        x += 8;
        if (Button("<-", 30, enabled: !playing && Edits.History.CanUndo)) Try(() => Undo());
        if (Button("->", 30, enabled: !playing && Edits.History.CanRedo)) Try(() => Redo());
        if (Button(Edits.History.Dirty ? "Guardar*" : "Guardar", 82))
        {
            Gui.CommitFocus();
            Try(() => SaveScene());
        }
        x += 8;
        if (Button("Gizmos", 68, DebugDraw.Enabled)) DebugDraw.Enabled = !DebugDraw.Enabled;
        if (Button("PC", 34, Preset == ViewPreset.PC)) Preset = ViewPreset.PC;
        if (Button("16:9", 46, Preset == ViewPreset.Mobile16x9)) Preset = ViewPreset.Mobile16x9;
        if (Button("20:9", 46, Preset == ViewPreset.Mobile20x9)) Preset = ViewPreset.Mobile20x9;

        if (Raylib.GetTime() - _statsTime > 0.25)
        {
            _statsTime = Raylib.GetTime();
            var r = _engine.Renderer;
            _stats = Gui.Fit($"{_engine.PlayState.ToUpperInvariant()}  |  FPS {_engine.Fps}  |  {_engine.FrameTimeMs:0.0} ms  |  DC {r.DrawCalls}  |  Vis {r.Visible}/{r.Visible + r.Culled}  |  Ent {_engine.Scene.Count}", width - x - 20);
        }
        int sw = Raylib.MeasureText(_stats, Gui.FontSize);
        Gui.Label(_stats, width - sw - 12, 11, Gui.Dim);
    }

    internal static void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) { Log.Exception("Editor", ex); }
    }

    public void OnShutdown()
    {
        Code.Shutdown();
        if (_target is { } t) Raylib.UnloadRenderTexture(t);
        _target = null;
        _engine.ViewportTarget = null;
    }
}
