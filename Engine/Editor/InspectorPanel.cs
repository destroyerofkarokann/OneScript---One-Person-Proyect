using System.Numerics;
using System.Text.Json;
using OneScript.Anim;
using OneScript.Modeling;
using OneScript.Core;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Editor;

enum FieldKind { Flag, Number, Vector, Text, Color, Choice, Picker, Json }

sealed class InspectorField : IEditTarget
{
    readonly InspectorPanel _panel;

    public InspectorField(InspectorPanel panel, string type, string group, string key)
    {
        _panel = panel;
        Type = type;
        Group = group;
        Key = key;
    }

    public string Type { get; }
    public string Group { get; }
    public string Key { get; }
    public int EntityId;
    public string Label = "";
    public string ShortLabel = "";
    public FieldKind Kind;
    public float[] Values = Array.Empty<float>();
    public string[] Parts = Array.Empty<string>();
    public string Text = "";
    public bool Flag;
    public Color Color;
    public bool Empty;
    public string Source = "";
    public string[] Options = Array.Empty<string>();

    float _dragValue, _dragStep;

    public void SetValues(ReadOnlySpan<float> values)
    {
        if (Values.Length != values.Length)
        {
            Values = new float[values.Length];
            Parts = new string[values.Length];
        }
        for (int i = 0; i < values.Length; i++)
        {
            if (Parts[i] != null && Values[i] == values[i]) continue;
            Values[i] = values[i];
            Parts[i] = Gui.Number(values[i]);
        }
    }

    public void Commit(int part, string text)
    {
        if (Kind is FieldKind.Number or FieldKind.Vector)
        {
            if (!Gui.ParseNumber(text, out float v))
            {
                Log.Warn($"{Key}: '{text}' no es un numero");
                return;
            }
            var next = (float[])Values.Clone();
            next[part] = v;
            _panel.Edit(this, () => _panel.ApplyNumbers(this, next));
            return;
        }
        if (Kind == FieldKind.Json)
        {
            EditorUI.Try(() =>
            {
                using var doc = JsonDocument.Parse(text);
                _panel.Edit(this, () => _panel.Apply(this, w => doc.RootElement.WriteTo(w)));
            });
            return;
        }
        _panel.Edit(this, () => _panel.Apply(this, w => w.WriteStringValue(text)));
    }

    public void DragStart(int part)
    {
        _panel.Begin(this);
        _dragValue = Values[part];
        _dragStep = Key == "rotation" ? 0.5f : MathF.Max(0.01f, MathF.Abs(_dragValue) * 0.01f);
    }

    public void Drag(int part, float delta)
    {
        if (part >= Values.Length) return;
        _dragValue += delta * _dragStep;
        var next = (float[])Values.Clone();
        next[part] = MathF.Round(_dragValue, 3);
        EditorUI.Try(() => _panel.ApplyNumbers(this, next));
    }

    public void DragEnd(int part) => _panel.End();
}

public sealed class InspectorPanel
{
    const string EnvironmentType = "@env";
    const int Row = 22;

    enum RowKind { Header, Group, Field }

    readonly record struct Line(RowKind Kind, string Title, string Key, InspectorField? Field, bool Enabled);

    static readonly string[] ShadingNames = { "lit", "cel", "unlit", "water" };
    static readonly (string Type, string Key, string Json)[] Extras =
    {
        ("MeshRenderer", "texture", "\"\""), ("MeshRenderer", "normalMap", "\"\""), ("MeshRenderer", "shadowTint", "\"\""), ("MeshRenderer", "tiling", "[1,1]"),
        ("Rig", "shadowTint", "\"\"")
    };
    static readonly JsonElement[] ExtraValues = Extras.Select(e => JsonDocument.Parse(e.Json).RootElement.Clone()).ToArray();

    readonly EditorUI _editor;
    readonly Engine _engine;
    readonly List<Line> _lines = new();
    readonly Dictionary<string, InspectorField> _fields = new();
    readonly HashSet<string> _toggled = new();
    readonly TextSlot _name;
    double _time = -10;
    int _entityId = -1;
    float _scroll, _total;

    public InspectorPanel(EditorUI editor, Engine engine)
    {
        _editor = editor;
        _engine = engine;
        _name = new TextSlot(t =>
        {
            if (_engine.Scene.FindById(_entityId) is { } e) EditorUI.Try(() => _editor.Edits.Edit($"Renombrar {e.Name}", e, () => _engine.Scene.Rename(e, t)));
        });
    }

    public void Invalidate() => _time = -10;

    Entity? Target(InspectorField f) => _engine.Scene.FindById(f.EntityId);

    internal void Begin(InspectorField f)
    {
        if (f.Type == EnvironmentType) _editor.Edits.BeginEnvironment($"Entorno: {f.Key}");
        else if (Target(f) is { } e) _editor.Edits.Begin($"{f.Key} de {e.Name}", e);
    }

    internal void End()
    {
        _editor.Edits.End();
        Invalidate();
    }

    internal void Edit(InspectorField f, Action action)
    {
        Begin(f);
        try { EditorUI.Try(action); }
        finally { End(); }
    }

    internal void Apply(InspectorField f, Action<Utf8JsonWriter> value)
    {
        string json = JsonUtil.Write(w =>
        {
            w.WriteStartObject();
            if (f.Group.Length > 0) w.WriteStartObject(f.Group);
            w.WritePropertyName(f.Key);
            value(w);
            if (f.Group.Length > 0) w.WriteEndObject();
            w.WriteEndObject();
        });
        using var doc = JsonDocument.Parse(json);
        if (f.Type == EnvironmentType) _engine.Environment.Read(doc.RootElement);
        else if (Target(f) is { } e)
        {
            if (f.Type.Length == 0) _engine.Scene.ApplyEntityJson(e, doc.RootElement);
            else if (e.GetComponent(f.Type) != null) _engine.Scene.AddOrUpdateComponent(e, f.Type, doc.RootElement);
        }
        Invalidate();
    }

    internal void ApplyNumbers(InspectorField f, float[] values)
    {
        void Write(Func<float, float> map) => Apply(f, w =>
        {
            if (f.Kind == FieldKind.Number)
            {
                w.WriteNumberValue(map(values[0]));
                return;
            }
            w.WriteStartArray();
            foreach (var v in values) w.WriteNumberValue(map(v));
            w.WriteEndArray();
        });

        try { Write(v => v); }
        catch (ArgumentException ex) when (ex.Message.Contains("entero")) { Write(MathF.Round); }
        if (f.Type.Length == 0 && f.Key == "rotation") f.SetValues(values);
    }

    InspectorField Field(int entity, string type, string group, string key)
    {
        string id = $"{type}/{group}/{key}";
        if (!_fields.TryGetValue(id, out var f)) _fields[id] = f = new InspectorField(this, type, group, key) { EntityId = entity, Label = key };
        return f;
    }

    void Rebuild(Entity? e)
    {
        _lines.Clear();
        if (e == null)
        {
            using var env = JsonDocument.Parse(_editor.Edits.EnvironmentJson());
            _lines.Add(new Line(RowKind.Header, "Entorno", EnvironmentType, null, true));
            AddFields(0, EnvironmentType, "", env.RootElement, null);
            return;
        }

        _lines.Add(new Line(RowKind.Header, "Transform", "", null, true));
        AddVector(e, "position", "Posicion", e.Position);
        var rotation = Field(e.Id, "", "", "rotation");
        rotation.Label = "Rotacion";
        rotation.Kind = FieldKind.Vector;
        bool same = rotation.Values.Length == 3 &&
            MathF.Abs(Quaternion.Dot(MathUtil.FromEuler(new Vector3(rotation.Values[0], rotation.Values[1], rotation.Values[2])), e.Rotation)) > 0.999999f;
        if (!same)
        {
            var euler = e.EulerAngles;
            rotation.SetValues(stackalloc float[] { MathF.Round(euler.X, 3), MathF.Round(euler.Y, 3), MathF.Round(euler.Z, 3) });
        }
        _lines.Add(new Line(RowKind.Field, "", "", rotation, true));
        AddVector(e, "scale", "Escala", e.Scale);

        using var doc = JsonDocument.Parse(_engine.Scene.SerializeEntity(e));
        foreach (var c in doc.RootElement.GetProperty("components").EnumerateArray())
        {
            string type = c.Str("type");
            var component = e.GetComponent(type);
            string title = component is MissingComponent ? type + " (sin clase)" : type;
            _lines.Add(new Line(RowKind.Header, title, type, null, c.Flag("enabled", true)));
            if (_toggled.Contains(type)) continue;
            AddFields(e.Id, type, "", c, component);
            for (int i = 0; i < Extras.Length; i++)
                if (Extras[i].Type == type && !c.TryGetProperty(Extras[i].Key, out _)) AddField(e.Id, type, "", Extras[i].Key, ExtraValues[i], component);
        }
    }

    void AddVector(Entity e, string key, string label, Vector3 v)
    {
        var f = Field(e.Id, "", "", key);
        f.Label = label;
        f.Kind = FieldKind.Vector;
        f.SetValues(stackalloc float[] { v.X, v.Y, v.Z });
        _lines.Add(new Line(RowKind.Field, "", "", f, true));
    }

    void AddFields(int entity, string type, string group, JsonElement data, Component? component)
    {
        foreach (var p in data.EnumerateObject())
        {
            if (group.Length == 0 && type != EnvironmentType && p.Name is "type" or "enabled" && group.Length == 0) continue;
            if (p.Value.ValueKind == JsonValueKind.Object && group.Length == 0)
            {
                string key = $"{type}/{p.Name}";
                int size = p.Value.EnumerateObject().Count();
                if (size == 0) continue;
                bool open = _toggled.Contains(key) != size <= 10;
                _lines.Add(new Line(RowKind.Group, p.Name, key, null, open));
                if (open) AddFields(entity, type, p.Name, p.Value, component);
                continue;
            }
            AddField(entity, type, group, p.Name, p.Value, component);
        }
    }

    void AddField(int entity, string type, string group, string key, JsonElement value, Component? component)
    {
        var f = Field(entity, type, group, key);
        _lines.Add(new Line(RowKind.Field, "", "", f, true));
        switch (value.ValueKind)
        {
            case JsonValueKind.True:
            case JsonValueKind.False:
                f.Kind = FieldKind.Flag;
                f.Flag = value.GetBoolean();
                return;
            case JsonValueKind.Number:
                f.Kind = FieldKind.Number;
                f.SetValues(stackalloc float[] { value.GetSingle() });
                return;
            case JsonValueKind.Array when value.GetArrayLength() is 2 or 3 && value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number):
            {
                f.Kind = FieldKind.Vector;
                Span<float> values = stackalloc float[value.GetArrayLength()];
                for (int i = 0; i < values.Length; i++) values[i] = value[i].GetSingle();
                f.SetValues(values);
                return;
            }
            case JsonValueKind.String:
                f.Text = value.GetString()!;
                bool optional = key == "shadowTint";
                if (optional || (f.Text.Length is 7 or 9 && f.Text[0] == '#' && f.Text.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0))
                {
                    f.Kind = FieldKind.Color;
                    f.Empty = f.Text.Length == 0;
                    f.Color = f.Empty ? Color.White : JsonUtil.ParseColor(f.Text);
                    return;
                }
                if (Choices(type, key, component) is { } options)
                {
                    f.Kind = FieldKind.Choice;
                    f.Options = options;
                    return;
                }
                f.Source = PickerSource(type, key);
                f.Kind = f.Source.Length > 0 ? FieldKind.Picker : FieldKind.Text;
                return;
            default:
                f.Kind = FieldKind.Json;
                f.Text = value.GetRawText().ReplaceLineEndings("").Replace("  ", "");
                return;
        }
    }

    string[]? Choices(string type, string key, Component? component)
    {
        if (component is ScriptBehaviour)
            return component.GetType().GetField(key)?.FieldType is { IsEnum: true } t ? Enum.GetNames(t) : null;
        return (type, key) switch
        {
            (_, "shading") => type == "MeshRenderer" ? ShadingNames : ShadingNames[..3],
            ("Collider", "shape") => Lower<ColliderShape>(),
            ("Camera", "mode") => Lower<OneScript.Core.CameraMode>(),
            ("Light", "kind") => Lower<LightType>(),
            ("RigBone", "kind") => Lower<RigPartKind>(),
            ("Rig18", "preset") => Lower<RigPreset>(),
            ("AnimatorRig18", "clip") => new[] { "auto", "idle", "walk", "run", "jump" },
            ("ParticleEmitter", "preset") => _engine.Particles.Presets.Select(p => p.Name).ToArray(),
            _ => null
        };
    }

    static string[] Lower<T>() where T : struct, Enum => Enum.GetNames<T>().Select(n => n.ToLowerInvariant()).ToArray();

    static string PickerSource(string type, string key) => (type, key) switch
    {
        ("MeshRenderer", "texture" or "normalMap") => "texture",
        ("MeshRenderer", "source") or ("Scatter", "model") => "model",
        ("AudioSource", "clip") => "sound",
        ("Camera" or "NavAgent", "target") => "entity",
        _ => ""
    };

    IEnumerable<string> PickerOptions(string source)
    {
        if (source == "entity") return _engine.Scene.Entities.Where(e => e.GetComponent<RigBone>() == null).Select(e => e.Name);
        var extensions = source switch { "texture" => AssetCache.TextureExtensions, "sound" => AssetCache.SoundExtensions, _ => AssetCache.ModelExtensions };
        string[] folders = { _engine.Paths.Models, _engine.Paths.Textures, _engine.Paths.Audio };
        var files = folders.Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories))
            .Where(f => extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Select(_engine.Paths.Relative)
            .OrderBy(f => f);
        return source == "model" ? AssetCache.Primitives.Select(p => AssetCache.PrimitivePrefix + p).Concat(files) : files;
    }

    public void Draw(Rectangle r)
    {
        Gui.PanelBox(r, "Inspector");
        var e = _editor.Selected is { IsDestroyed: false } s ? s : null;
        int id = e?.Id ?? 0;
        if (id != _entityId)
        {
            _entityId = id;
            _fields.Clear();
            _scroll = 0;
            Invalidate();
        }
        if (Raylib.GetTime() - _time > (_engine.Simulating ? 0.2 : 0.1))
        {
            _time = Raylib.GetTime();
            Rebuild(e);
        }

        float x = r.X + 8, width = r.Width - 16, y = r.Y + 30;
        if (e != null)
        {
            if (Gui.Checkbox(new Rectangle(x, y + 2, 20, 20), e.Active)) _editor.Edits.Edit($"Activar {e.Name}", e, () => e.Active = !e.Active);
            Gui.TextField(_name, 0, new Rectangle(x + 26, y, width - 26, 24), e.Name, size: 16);
            y += 29;
            var tag = Field(e.Id, "", "", "tag");
            tag.Kind = FieldKind.Text;
            Gui.Label("Tag", x, y + 4, Gui.Dim, 14);
            Gui.TextField(tag, 0, new Rectangle(x + 30, y, 124, 21), e.Tag, hint: "sin tag");
            var layer = Field(e.Id, "", "", "layer");
            layer.Kind = FieldKind.Number;
            layer.SetValues(stackalloc float[] { e.Layer });
            Gui.Label("Capa", x + 164, y + 4, Gui.Dim, 14);
            Gui.TextField(layer, 0, new Rectangle(x + 204, y, width - 204, 21), layer.Parts[0], true);
            y += 27;
        }
        else
        {
            Gui.Label(Gui.Fit($"Escena: {_engine.Scene.Name}", width), x, y, Gui.Text);
            Gui.Label(Gui.Fit(_editor.ScenePath, width, 14), x, y + 20, Gui.Dim, 14);
            y += 42;
        }

        var content = new Rectangle(r.X + 1, y, r.Width - 2, r.Y + r.Height - y - 2);
        if (Gui.Hovered(content)) _scroll -= Raylib.GetMouseWheelMove() * Row * 3;
        _scroll = Math.Clamp(_scroll, 0, MathF.Max(0, _total - content.Height));
        Gui.BeginClip(content);
        float top = y;
        bool changed = false;
        y -= _scroll;
        for (int i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            float h = line.Kind == RowKind.Header ? Row + 8 : Row + 1;
            if (y + h > content.Y && y < content.Y + content.Height)
            {
                if (line.Kind == RowKind.Field) DrawField(line.Field!, x, y, width);
                else if (DrawHeader(line, e, x, y, width))
                {
                    changed = true;
                    break;
                }
            }
            y += h;
        }
        if (e != null && !changed)
        {
            var add = new Rectangle(x, y + 8, width, 26);
            if (Gui.Button(add, "+ Anadir componente")) OpenAdd(e, add);
            y += 44;
        }
        Gui.EndClip();
        if (!changed) _total = y + _scroll - top + 8;
    }

    bool DrawHeader(Line line, Entity? e, float x, float y, float width)
    {
        bool group = line.Kind == RowKind.Group;
        var bar = new Rectangle(x - 4, y + (group ? 0 : 5), width + 8, Row);
        bool open = group ? line.Enabled : !_toggled.Contains(line.Key);
        bool component = !group && line.Key.Length > 0 && line.Key != EnvironmentType;
        if (!group) Raylib.DrawRectangleRec(bar, Gui.Header);
        if (component || group) Gui.Label(open ? "v" : ">", bar.X + 6, bar.Y + 3, Gui.Dim);
        Gui.Label(Gui.Fit(line.Title, width - 76), bar.X + 20, bar.Y + 3, group ? Gui.Dim : Gui.Accent);
        if (component && e?.GetComponent(line.Key) is { } c)
        {
            if (Gui.Checkbox(new Rectangle(bar.X + bar.Width - 46, bar.Y + 2, 18, 18), c.Enabled))
            {
                _editor.Edits.Edit($"Activar {line.Key}", e, () => c.Enabled = !c.Enabled);
                Invalidate();
                return true;
            }
            var cross = new Rectangle(bar.X + bar.Width - 24, bar.Y + 2, 18, 18);
            Gui.Label("x", cross.X + 5, cross.Y, Gui.Hovered(cross) ? Gui.Error : Gui.Dim);
            if (Gui.Clicked(cross))
            {
                Gui.CommitFocus();
                EditorUI.Try(() => Remove(e, c));
                return true;
            }
        }
        if ((component || group) && Gui.Clicked(bar))
        {
            if (!_toggled.Remove(line.Key)) _toggled.Add(line.Key);
            Invalidate();
        }
        return false;
    }

    void Remove(Entity e, Component c)
    {
        _editor.Edits.Edit($"Quitar {c.TypeName}", e, () =>
        {
            bool rig = c is UniversalRig or UniversalRig18;
            e.RemoveComponent(c);
            if (!rig) return;
            foreach (var bone in e.Children.Where(k => k.GetComponent<RigBone>() != null).ToArray()) _engine.Scene.Destroy(bone);
        });
        Invalidate();
    }

    void OpenAdd(Entity e, Rectangle at)
    {
        MenuItem Item(string label, string json) => new(label, () => EditorUI.Try(() => Add(e, label, json)));
        var items = new List<MenuItem>();
        bool collider = e.GetComponent<Collider>() != null;
        if (e.GetComponent<UniversalRig18>() == null || e.GetComponent("AnimatorRig18") == null) items.Add(Item("AnimatorRig18 (personaje de 18 huesos)", """{"rig18":{},"animator18":{}}"""));
        foreach (var type in ComponentFactory.Types.OrderBy(t => ComponentFactory.IsBuiltin(t) ? 0 : 1).ThenBy(t => t))
        {
            if (type is "RigBone" or "Collider" or "Rig18" or "AnimatorRig18" || e.GetComponent(type) != null) continue;
            bool shape = type.EndsWith("Collider") && ComponentFactory.IsBuiltin(type);
            if (shape && collider) continue;
            string json = shape
                ? "{\"collider\":{\"shape\":\"" + type[..^8].ToLowerInvariant() + "\"}}"
                : "{\"components\":[{\"type\":\"" + type + "\"}]}";
            items.Add(Item(ComponentFactory.IsBuiltin(type) ? type : $"{type} (script)", json));
        }
        Gui.Open(new MenuPopup(at.X, at.Y + at.Height, at.Width, items, true));
    }

    public void Add(Entity e, string label, string json)
    {
        using var doc = JsonDocument.Parse(json);
        _editor.Edits.Edit($"Anadir {label}", e, () => _engine.Scene.ApplyEntityJson(e, doc.RootElement));
        Invalidate();
    }

    void DrawField(InspectorField f, float x, float y, float width)
    {
        const float LabelWidth = 98;
        if (f.ShortLabel.Length == 0) f.ShortLabel = Gui.Fit(f.Label, LabelWidth - 4, 14);
        float indent = f.Group.Length > 0 ? 10 : 0;
        Gui.Label(f.ShortLabel, x + indent, y + 4, Gui.Dim, 14);
        float cx = x + LabelWidth, cw = width - LabelWidth;
        const float H = 20;
        switch (f.Kind)
        {
            case FieldKind.Flag:
                if (Gui.Checkbox(new Rectangle(cx, y + 1, 18, 18), f.Flag))
                {
                    bool next = !f.Flag;
                    Gui.CommitFocus();
                    Edit(f, () => Apply(f, w => w.WriteBooleanValue(next)));
                }
                break;
            case FieldKind.Number:
                Gui.TextField(f, 0, new Rectangle(cx, y, cw, H), f.Parts[0], true);
                break;
            case FieldKind.Vector:
            {
                int n = f.Values.Length;
                float w = (cw - (n - 1) * 3) / n;
                for (int i = 0; i < n; i++) Gui.TextField(f, i, new Rectangle(cx + i * (w + 3), y, w, H), f.Parts[i], true);
                break;
            }
            case FieldKind.Color:
            {
                var swatch = new Rectangle(cx, y, 44, H);
                Raylib.DrawRectangleRec(swatch, f.Empty ? Gui.Field : f.Color);
                Raylib.DrawRectangleLinesEx(swatch, 1, Gui.Hovered(swatch) ? Gui.Accent : Gui.Border);
                if (Gui.Clicked(swatch))
                {
                    Gui.CommitFocus();
                    Begin(f);
                    Gui.Open(new ColorPopup(cx - 80, y + H + 2, f.Color, c => EditorUI.Try(() => Apply(f, w => w.WriteStringValue(JsonUtil.ToHex(c)))), End));
                }
                Gui.TextField(f, 0, new Rectangle(cx + 48, y, cw - 48, H), f.Text, hint: "(de la escena)");
                break;
            }
            case FieldKind.Choice:
            {
                var box = new Rectangle(cx, y, cw, H);
                Raylib.DrawRectangleRec(box, Gui.Hovered(box) ? Gui.Hover : Gui.Field);
                Raylib.DrawRectangleLinesEx(box, 1, Gui.Border);
                Gui.Label(f.Text, cx + 5, y + 3, Gui.Text, 14);
                Gui.Label("v", cx + cw - 14, y + 3, Gui.Dim, 14);
                if (Gui.Clicked(box)) OpenPicker(f, box, f.Options, false);
                break;
            }
            case FieldKind.Picker:
            {
                Gui.TextField(f, 0, new Rectangle(cx, y, cw - 26, H), f.Text, hint: "(ninguno)");
                if (Gui.Button(new Rectangle(cx + cw - 24, y, 24, H), "...", size: 14)) OpenPicker(f, new Rectangle(cx - 60, y, cw + 60, H), PickerOptions(f.Source), f.Source is "texture" or "entity");
                break;
            }
            default:
                Gui.TextField(f, 0, new Rectangle(cx, y, cw, H), f.Text);
                break;
        }
    }

    void OpenPicker(InspectorField f, Rectangle at, IEnumerable<string> options, bool none)
    {
        Gui.CommitFocus();
        MenuItem Item(string label, string value) => new(label, () => Edit(f, () => Apply(f, w => w.WriteStringValue(value))));
        var items = options.Select(o => Item(o, o));
        if (none) items = items.Prepend(Item("(ninguno)", ""));
        Gui.Open(new MenuPopup(at.X, at.Y + at.Height + 1, at.Width, items, true));
    }
}
