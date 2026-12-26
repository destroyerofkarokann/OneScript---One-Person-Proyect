using System.Numerics;
using System.Text.Json;
using OneScript.Anim;
using OneScript.Modeling;
using OneScript.Core;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Editor;

public sealed class HierarchyPanel
{
    const int Row = 20;

    readonly EditorUI _editor;
    readonly Engine _engine;
    readonly HashSet<int> _toggled = new();
    readonly TextSlot _search, _rename;
    string _query = "";
    string _title = "";
    int _count = -1;
    float _scroll, _total;
    int _renaming;
    int _reveal;
    int _dragId;
    Vector2 _dragFrom;
    bool _dragging;
    int _clickId;
    double _clickTime;
    Entity? _dropTarget;

    public HierarchyPanel(EditorUI editor, Engine engine)
    {
        _editor = editor;
        _engine = engine;
        _search = new TextSlot(t =>
        {
            _query = t;
            _scroll = 0;
        });
        _rename = new TextSlot(t =>
        {
            if (_engine.Scene.FindById(_renaming) is { } e) EditorUI.Try(() => _editor.Edits.Edit($"Renombrar {e.Name}", e, () => _engine.Scene.Rename(e, t)));
        });
    }

    public void Reveal(Entity? e)
    {
        if (e == null) return;
        for (var p = e.Parent; p != null; p = p.Parent)
            if (Collapsed(p)) Toggle(p);
        _reveal = e.Id;
    }

    bool Collapsed(Entity e) => _toggled.Contains(e.Id) != (e.GetComponent<UniversalRig>() != null || e.GetComponent<UniversalRig18>() != null);

    void Toggle(Entity e)
    {
        if (!_toggled.Remove(e.Id)) _toggled.Add(e.Id);
    }

    public void StartRename(Entity e)
    {
        _renaming = e.Id;
        Reveal(e);
        Gui.Focus(_rename, 0, e.Name);
    }

    public void Draw(Rectangle r)
    {
        var scene = _engine.Scene;
        if (_count != scene.Count) _title = $"Jerarquia ({_count = scene.Count})";
        Gui.PanelBox(r, _title);
        if (Gui.Button(new Rectangle(r.X + r.Width - 66, r.Y + 2, 62, 20), "+ Crear", size: 14)) OpenCreate(r.X + r.Width - 66, r.Y + 24);
        Gui.TextField(_search, 0, new Rectangle(r.X + 4, r.Y + 27, r.Width - 8, 20), _query, live: true, hint: "Buscar entidad...");

        var content = new Rectangle(r.X + 1, r.Y + 50, r.Width - 2, r.Height - 51);
        if (Gui.Hovered(content)) _scroll -= Raylib.GetMouseWheelMove() * Row * 3;
        _scroll = Math.Clamp(_scroll, 0, MathF.Max(0, _total - content.Height + 8));
        _dropTarget = null;

        Gui.BeginClip(content);
        float y = content.Y + 2 - _scroll;
        var list = scene.Entities;
        if (_query.Length > 0)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Name.Contains(_query, StringComparison.OrdinalIgnoreCase) || (list[i].Tag.Length > 0 && list[i].Tag.Contains(_query, StringComparison.OrdinalIgnoreCase)))
                    y = DrawRow(list[i], 0, content, y);
        }
        else
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Parent == null) y = DrawTree(list[i], 0, content, y);
        }
        Gui.EndClip();
        _reveal = 0;
        _total = y + _scroll - content.Y;
        if (scene.Count == 0) Gui.Label("Escena vacia", content.X + 10, content.Y + 8, Gui.Dim);

        if (_dropTarget == null && Gui.RightClicked(content)) OpenCreate(Gui.Mouse.X, Gui.Mouse.Y);
        UpdateDrag(content);
    }

    void UpdateDrag(Rectangle content)
    {
        if (_dragId == 0) return;
        if (_engine.Scene.FindById(_dragId) is not { } e || _query.Length > 0)
        {
            _dragId = 0;
            _dragging = false;
            return;
        }
        if (!_dragging && Vector2.Distance(Gui.Mouse, _dragFrom) > 6) _dragging = true;
        bool valid = _dropTarget == null || (_dropTarget != e && !_dropTarget.IsDescendantOf(e));
        if (_dragging)
        {
            string text = _dropTarget == null ? $"{e.Name} -> raiz" : valid ? $"{e.Name} -> {_dropTarget.Name}" : e.Name;
            var box = new Rectangle(Gui.Mouse.X + 12, Gui.Mouse.Y + 6, Raylib.MeasureText(text, 14) + 12, 20);
            Raylib.DrawRectangleRec(box, Gui.Header);
            Raylib.DrawRectangleLinesEx(box, 1, valid ? Gui.Accent : Gui.Error);
            Gui.Label(text, box.X + 6, box.Y + 3, Gui.Text, 14);
        }
        if (Raylib.IsMouseButtonDown(MouseButton.Left)) return;
        _dragId = 0;
        bool drop = _dragging && valid && Gui.Hovered(content);
        _dragging = false;
        if (drop && _dropTarget != e.Parent) SetParent(e, _dropTarget);
    }

    void SetParent(Entity e, Entity? parent)
    {
        EditorUI.Try(() => _editor.Edits.Edit($"Emparentar {e.Name}", e, () => e.SetParent(parent, true)));
        Reveal(e);
    }

    float DrawTree(Entity e, int depth, Rectangle content, float y)
    {
        y = DrawRow(e, depth, content, y);
        if (e.Children.Count == 0 || Collapsed(e)) return y;
        for (int i = 0; i < e.Children.Count; i++) y = DrawTree(e.Children[i], depth + 1, content, y);
        return y;
    }

    float DrawRow(Entity e, int depth, Rectangle content, float y)
    {
        if (_reveal == e.Id)
        {
            if (y < content.Y) _scroll = MathF.Max(0, _scroll - (content.Y - y) - Row);
            else if (y + Row > content.Y + content.Height) _scroll += y + Row * 2 - content.Y - content.Height;
        }
        if (y + Row < content.Y || y > content.Y + content.Height) return y + Row;

        var row = new Rectangle(content.X + 2, y, content.Width - 4, Row);
        bool hover = Gui.Hovered(row);
        if (hover) _dropTarget = e;
        if (_editor.Selected == e) Raylib.DrawRectangleRec(row, Gui.Selected);
        else if (hover) Raylib.DrawRectangleRec(row, _dragging ? Gui.Header : Gui.Hover);
        float x = row.X + 4 + depth * 14;
        var arrow = new Rectangle(x, y, 14, Row);
        if (e.Children.Count > 0 && _query.Length == 0) Gui.Label(Collapsed(e) ? ">" : "v", x + 2, y + 2, Gui.Dim);

        if (_renaming == e.Id && Gui.IsFocused(_rename))
        {
            Gui.TextField(_rename, 0, new Rectangle(x + 14, y, row.X + row.Width - x - 14, Row), e.Name);
            return y + Row;
        }
        Gui.Label(Gui.Fit(e.Name, row.X + row.Width - x - 18), x + 16, y + 2, e.ActiveInHierarchy ? Gui.Text : Gui.Dim);

        if (hover && Raylib.IsMouseButtonPressed(MouseButton.Left))
        {
            if (e.Children.Count > 0 && _query.Length == 0 && Gui.Hovered(arrow)) Toggle(e);
            else
            {
                Gui.CodeFocus = false;
                bool twice = _clickId == e.Id && Raylib.GetTime() - _clickTime < 0.35;
                _clickId = e.Id;
                _clickTime = Raylib.GetTime();
                _editor.Select(e, false);
                if (twice) _editor.FocusSelected();
                _dragId = e.Id;
                _dragFrom = Gui.Mouse;
            }
        }
        if (hover && Raylib.IsMouseButtonPressed(MouseButton.Right))
        {
            _editor.Select(e, false);
            Gui.CodeFocus = false;
            Gui.Open(new MenuPopup(Gui.Mouse.X, Gui.Mouse.Y, 210, new[]
            {
                new MenuItem("Renombrar        F2", () => StartRename(e)),
                new MenuItem("Duplicar       Ctrl+D", () => EditorUI.Try(_editor.DuplicateSelected)),
                new MenuItem("Crear hijo...", () => OpenCreate(Gui.Mouse.X, Gui.Mouse.Y, e)),
                new MenuItem("Mover a la raiz", () => SetParent(e, null), e.Parent != null),
                new MenuItem("Guardar como prefab", () => EditorUI.Try(() => SavePrefab(e))),
                new MenuItem("Borrar            Supr", () => EditorUI.Try(_editor.DeleteSelected))
            }));
        }
        return y + Row;
    }

    void SavePrefab(Entity e)
    {
        string name = ProjectPaths.SafeName(e.Name);
        string full = Path.Combine(_engine.Paths.Prefabs, name + ".prefab.json");
        for (int i = 1; File.Exists(full); i++) full = Path.Combine(_engine.Paths.Prefabs, $"{name}_{i}.prefab.json");
        _engine.Scene.SavePrefabFile(e, full);
        Log.Info($"Prefab guardado: {_engine.Paths.Relative(full)}");
    }

    void OpenCreate(float x, float y, Entity? parent = null)
    {
        MenuItem Item(string label, string name, string json, float height = 0f) => new(label, () => EditorUI.Try(() => Create(name, json, parent, height)));
        Gui.Open(new MenuPopup(x, y, 200, new[]
        {
            Item("Entidad vacia", "Entidad", "{}"),
            Item("Cubo", "Cubo", """{"primitive":"cube","collider":true}""", 0.5f),
            Item("Esfera", "Esfera", """{"primitive":"sphere","collider":{"shape":"sphere"}}""", 0.5f),
            Item("Cilindro", "Cilindro", """{"primitive":"cylinder","collider":true}""", 0.5f),
            Item("Plano", "Plano", """{"primitive":"plane","scale":[10,1,10],"collider":true}"""),
            Item("Luz", "Luz", """{"light":{"kind":"point"}}""", 3f),
            Item("Camara", "Camara", """{"camera":{"mode":"fixed"}}""", 2f),
            Item("Personaje Rig18", "Personaje", """{"rig18":{},"animator18":{},"collider":{"shape":"capsule","radius":0.3,"height":1.7,"center":[0,0.85,0]},"motor":{}}"""),
            Item("Particulas", "Particulas", """{"emitter":{"preset":"fire"}}""")
        }));
    }

    public Entity Create(string name, string json, Entity? parent = null, float height = 0f)
    {
        using var doc = JsonDocument.Parse(json);
        var e = _editor.Edits.Create($"Crear {name}", () =>
        {
            var made = _engine.Scene.Create(name, parent);
            if (parent == null) made.Position = _editor.GroundPoint + new Vector3(0, height, 0);
            try { _engine.Scene.ApplyEntityJson(made, doc.RootElement); }
            catch
            {
                _engine.Scene.Destroy(made);
                throw;
            }
            return made;
        });
        _editor.Select(e);
        return e;
    }
}
