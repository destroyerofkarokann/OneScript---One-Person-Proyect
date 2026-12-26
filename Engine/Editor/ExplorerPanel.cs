using OneScript.Audio;
using OneScript.Core;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Editor;

public sealed class ExplorerPanel
{
    const int Row = 20;

    readonly EditorUI _editor;
    readonly Engine _engine;
    readonly AssetImporter _importer;
    string _dir = "";
    string _title = "Project/";
    string _selected = "";
    float _scroll;
    (string Name, string Rel, bool Dir)[] _entries = Array.Empty<(string, string, bool)>();
    double _time = -10, _clickTime;
    string _click = "";

    public ExplorerPanel(EditorUI editor, Engine engine)
    {
        _editor = editor;
        _engine = engine;
        _importer = new AssetImporter(engine.Paths);
    }

    public AssetImporter Importer => _importer;
    public string Selected => _selected;

    public void Update()
    {
        if (_importer.Poll() is { Count: > 0 } done) Reveal(done[^1]);
    }

    public void Reveal(string rel)
    {
        int cut = rel.LastIndexOf('/');
        Navigate(cut < 0 ? "" : rel[..cut]);
        _selected = rel;
        int index = Array.FindIndex(_entries, e => e.Rel == rel);
        _scroll = MathF.Max(0, (index - 3) * Row);
    }

    static bool Ends(string rel, string[] extensions) => extensions.Any(x => rel.EndsWith(x, StringComparison.OrdinalIgnoreCase));
    static bool IsScene(string rel) => rel.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase);
    static bool IsPrefab(string rel) => rel.EndsWith(".prefab.json", StringComparison.OrdinalIgnoreCase);

    public void Draw(Rectangle r)
    {
        if (Raylib.GetTime() - _time > 1.5) Refresh();
        Gui.PanelBox(r, _title);
        if (Gui.Button(new Rectangle(r.X + r.Width - 78, r.Y + 2, 74, 20), _importer.DialogOpen ? "..." : "Importar", size: 14)) _importer.OpenDialog();
        if (Gui.Button(new Rectangle(r.X + r.Width - 142, r.Y + 2, 60, 20), "+ Script", size: 14)) NewScript();

        bool footer = _selected.Length > 0;
        var content = new Rectangle(r.X + 1, r.Y + 25, r.Width - 2, r.Height - 26 - (footer ? 28 : 0));
        float max = MathF.Max(0, _entries.Length * Row + 6 - content.Height);
        if (Gui.Hovered(content)) _scroll -= Raylib.GetMouseWheelMove() * Row * 3;
        _scroll = Math.Clamp(_scroll, 0, max);

        (string Name, string Rel, bool Dir)? pressed = null;
        Gui.BeginClip(content);
        float y = content.Y + 2 - _scroll;
        foreach (var entry in _entries)
        {
            var row = new Rectangle(content.X + 2, y, content.Width - 4, Row);
            y += Row;
            if (row.Y + Row < content.Y || row.Y > content.Y + content.Height) continue;
            bool hover = Gui.Hovered(row);
            if (!entry.Dir && entry.Rel == _selected) Raylib.DrawRectangleRec(row, Gui.Selected);
            else if (hover) Raylib.DrawRectangleRec(row, Gui.Hover);
            if (entry.Dir) Gui.Label("+", row.X + 6, row.Y + 2, Gui.Accent);
            Gui.Label(Gui.Fit(entry.Name, row.Width - 30), row.X + 22, row.Y + 2, entry.Dir ? Gui.Accent : Gui.Text);
            if (hover && Raylib.IsMouseButtonPressed(MouseButton.Left)) pressed = entry;
        }
        Gui.EndClip();
        if (footer) DrawActions(new Rectangle(r.X + 4, r.Y + r.Height - 26, r.Width - 8, 22));

        if (pressed is not { } p) return;
        bool twice = Raylib.GetTime() - _clickTime < 0.35 && _click == p.Rel;
        _click = p.Rel;
        _clickTime = Raylib.GetTime();
        if (p.Dir) Navigate(p.Rel);
        else
        {
            _selected = p.Rel;
            if (IsScene(p.Rel) || IsPrefab(p.Rel) || !CodeEditorPanel.CanOpen(p.Rel))
            {
                if (twice) EditorUI.Try(() => Open(p.Rel));
            }
            else if (!twice) EditorUI.Try(() => _editor.Code.Open(p.Rel));
        }
    }

    void DrawActions(Rectangle r)
    {
        string rel = _selected;
        float x = r.X, w = (r.Width - 4) / 2;
        void Action(string label, Action run, bool enabled = true)
        {
            if (Gui.Button(new Rectangle(x, r.Y, w, r.Height), label, enabled: enabled, size: 14)) EditorUI.Try(run);
            x += w + 4;
        }

        bool target = _editor.Selected is { IsDestroyed: false };
        if (IsScene(rel)) Action("Abrir escena", () => Open(rel));
        else if (IsPrefab(rel) || Ends(rel, AssetCache.ModelExtensions)) Action("Instanciar", () => Open(rel));
        else if (Ends(rel, AssetCache.TextureExtensions)) Action("Asignar textura", () => AssignTexture(rel), target);
        else if (Ends(rel, AssetCache.SoundExtensions))
        {
            Action("Asignar audio", () => AssignAudio(rel), target);
            Action("Escuchar", () => _engine.Audio.Play(rel));
        }
        if (CodeEditorPanel.CanOpen(rel)) Action("Ver codigo", () => _editor.Code.Open(rel));
    }

    public void AssignTexture(string rel)
    {
        if (_editor.Selected is not { IsDestroyed: false } e) return;
        if (e.GetComponent<MeshRenderer>() is not { } mesh) throw new InvalidOperationException($"'{e.Name}' no tiene MeshRenderer");
        _editor.Edits.Edit($"Textura de {e.Name}", e, () => mesh.SetTexture(rel));
    }

    public void AssignAudio(string rel)
    {
        if (_editor.Selected is not { IsDestroyed: false } e) return;
        _editor.Edits.Edit($"Audio de {e.Name}", e, () =>
        {
            if (e.GetComponent<AudioSource>() is { } source) source.Clip = rel;
            else e.AddComponent(new AudioSource { Clip = rel });
        });
    }

    void NewScript() => Gui.Open(new PromptPopup("Nombre de la clase del nuevo script", "NuevoScript", name => EditorUI.Try(() =>
    {
        if (_editor.Scripts is not { } scripts) throw new InvalidOperationException("Sin compilador de scripts");
        string path = scripts.PathFor(name);
        if (File.Exists(path)) throw new InvalidOperationException($"Ya existe {_engine.Paths.Relative(path)}");
        scripts.Write(name, null);
        string rel = _engine.Paths.Relative(path);
        Reveal(rel);
        _editor.Code.Open(rel);
    })));

    void Navigate(string rel)
    {
        _dir = rel;
        _scroll = 0;
        _selected = "";
        Refresh();
    }

    void Refresh()
    {
        _time = Raylib.GetTime();
        try
        {
            string full = _dir.Length == 0 ? _engine.Paths.Root : _engine.Paths.Resolve(_dir);
            if (!Directory.Exists(full))
            {
                _dir = "";
                full = _engine.Paths.Root;
            }
            var list = new List<(string, string, bool)>();
            if (_dir.Length > 0)
            {
                string parent = Path.GetDirectoryName(_dir.Replace('/', Path.DirectorySeparatorChar))?.Replace('\\', '/') ?? "";
                list.Add(("..", parent, true));
            }
            foreach (var d in Directory.GetDirectories(full).OrderBy(x => x))
                list.Add((Path.GetFileName(d), _engine.Paths.Relative(d), true));
            foreach (var f in Directory.GetFiles(full).OrderBy(x => x))
                if (!f.EndsWith(".tmp")) list.Add((Path.GetFileName(f), _engine.Paths.Relative(f), false));
            _entries = list.ToArray();
            _title = Gui.Fit(_dir.Length == 0 ? "Project/" : _dir, 100);
        }
        catch (Exception ex)
        {
            Log.Exception("Explorador", ex);
            _dir = "";
        }
    }

    public void Open(string rel)
    {
        if (IsScene(rel))
        {
            _editor.RequestLoad(rel);
            return;
        }
        _editor.Stop();
        string name = Path.GetFileNameWithoutExtension(rel);
        if (IsPrefab(rel))
        {
            _editor.Select(_editor.Edits.Create($"Instanciar {name}", () => _engine.Scene.InstantiateFile(_engine.Paths.Resolve(rel, ".prefab.json"), null, _editor.SpawnPoint)));
            return;
        }
        if (Ends(rel, AssetCache.ModelExtensions))
        {
            _editor.Select(_editor.Edits.Create($"Instanciar {name}", () =>
            {
                var e = _engine.Scene.Create(name);
                e.Position = _editor.SpawnPoint;
                try { e.AddComponent(new MeshRenderer { Source = rel }); }
                catch
                {
                    _engine.Scene.Destroy(e);
                    throw;
                }
                return e;
            }));
            return;
        }
        Log.Info($"Sin accion para {rel}");
    }
}
