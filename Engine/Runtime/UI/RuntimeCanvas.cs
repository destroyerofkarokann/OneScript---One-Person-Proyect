using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.UI;

public enum UiKind { Panel, Text, Bar, Image, Button }

public enum UiAlign { Left, Center, Right }

public sealed class UiElement
{
    public string Id = "";
    public UiKind Kind;
    public Vector2 Anchor = new(0.5f, 0.5f);
    public Vector2 Offset;
    public Vector2 Size = new(240, 64);
    public Vector2 Pivot = new(0.5f, 0.5f);
    public string Text = "";
    public int FontSize = 28;
    public UiAlign Align = UiAlign.Center;
    public Color Color = Color.White;
    public Color Background = new(16, 18, 24, 170);
    public Color Fill = new(90, 200, 110, 255);
    public float Value = 1f;
    public float Roundness = 0.25f;
    public string Image = "";
    public string Event = "";
    public bool Visible = true;
    public int Layer;
    public int Clicks { get; internal set; }
    public bool Hover { get; internal set; }
    public bool Pressed { get; internal set; }
    internal Rectangle Rect;
    internal TextureAsset? Texture;

    public string EventName => Event.Length > 0 ? Event : "ui:" + Id;

    public static UiKind ParseKind(string text) =>
        Enum.TryParse<UiKind>(text, true, out var k) ? k : throw JsonUtil.Bad("type", "panel, text, bar, image o button");

    public void Read(JsonElement d)
    {
        if (d.Has("anchor", out var a)) Anchor = a.ValueKind == JsonValueKind.String ? NamedAnchor(a.GetString() ?? "") : d.Vec2("anchor", Anchor);
        Offset = d.Vec2("offset", Offset);
        if (d.Has("size")) Size = d.Vec2("size", Size);
        Pivot = d.Vec2("pivot", Pivot);
        if (d.Has("text")) Text = d.Str("text");
        FontSize = Math.Clamp(d.Int("fontSize", FontSize), 6, 200);
        if (d.Has("align"))
            Align = Enum.TryParse<UiAlign>(d.Str("align"), true, out var al) ? al : throw JsonUtil.Bad("align", "left, center o right");
        Color = d.Col("color", Color);
        Background = d.Col("background", Background);
        Fill = d.Col("fill", Fill);
        if (d.Has("value")) Value = Math.Clamp(d.Num("value"), 0f, 1f);
        Roundness = Math.Clamp(d.Num("roundness", Roundness), 0f, 1f);
        if (d.Has("image")) Image = d.Str("image");
        Event = d.Str("event", Event);
        Visible = d.Flag("visible", Visible);
        Layer = d.Int("layer", Layer);
    }

    static Vector2 NamedAnchor(string name) => name.ToLowerInvariant() switch
    {
        "topleft" or "top-left" => new(0, 0),
        "top" => new(0.5f, 0),
        "topright" or "top-right" => new(1, 0),
        "left" => new(0, 0.5f),
        "center" => new(0.5f, 0.5f),
        "right" => new(1, 0.5f),
        "bottomleft" or "bottom-left" => new(0, 1),
        "bottom" => new(0.5f, 1),
        "bottomright" or "bottom-right" => new(1, 1),
        _ => throw JsonUtil.Bad("anchor", "[x,y] en 0..1 o topLeft, top, topRight, left, center, right, bottomLeft, bottom, bottomRight")
    };

    public void Write(Utf8JsonWriter w)
    {
        w.WriteString("id", Id);
        w.WriteString("type", Kind.ToString().ToLowerInvariant());
        w.WriteVec2("anchor", Anchor);
        w.WriteVec2("offset", Offset);
        w.WriteVec2("size", Size);
        w.WriteVec2("pivot", Pivot);
        w.WriteString("text", Text);
        w.WriteNumber("fontSize", FontSize);
        w.WriteString("align", Align.ToString().ToLowerInvariant());
        w.WriteColor("color", Color);
        w.WriteColor("background", Background);
        w.WriteColor("fill", Fill);
        w.WriteNumber("value", Value);
        w.WriteNumber("roundness", Roundness);
        w.WriteString("image", Image);
        w.WriteString("event", Event);
        w.WriteBoolean("visible", Visible);
        w.WriteNumber("layer", Layer);
    }
}

public sealed class RuntimeCanvas
{
    readonly AssetCache _assets;
    readonly EventBus _events;
    readonly InputSystem _input;
    readonly List<UiElement> _elements = new();
    readonly List<UiElement> _sorted = new();
    bool _dirty;
    UiElement? _pressed;

    public Vector2 Reference = new(1280, 720);
    public bool Visible = true;
    public bool PointerOverUi { get; private set; }

    public RuntimeCanvas(AssetCache assets, EventBus events, InputSystem input)
    {
        _assets = assets;
        _events = events;
        _input = input;
    }

    public IReadOnlyList<UiElement> Elements => _elements;

    public UiElement? Find(string id)
    {
        for (int i = 0; i < _elements.Count; i++)
            if (_elements[i].Id == id) return _elements[i];
        return null;
    }

    public UiElement Require(string id) => Find(id) ?? throw new KeyNotFoundException($"No existe el elemento de UI '{id}'");

    public UiElement Create(string id, UiKind kind, JsonElement? data = null)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Falta 'id'");
        if (Find(id) != null) throw new InvalidOperationException($"Ya existe el elemento de UI '{id}' (usa action:update)");
        var e = new UiElement { Id = id, Kind = kind };
        if (kind == UiKind.Text) e.Background = new Color(0, 0, 0, 0);
        if (kind == UiKind.Bar) e.Size = new Vector2(320, 26);
        if (kind == UiKind.Button) e.Background = new Color(52, 92, 170, 230);
        if (data is { } d) Apply(e, d);
        _elements.Add(e);
        _dirty = true;
        return e;
    }

    public void Apply(UiElement e, JsonElement d)
    {
        string oldImage = e.Image;
        e.Read(d);
        if (e.Image != oldImage || (e.Image.Length > 0 && e.Texture == null))
        {
            var next = e.Image.Length > 0 ? _assets.AcquireTexture(e.Image) : null;
            _assets.Release(e.Texture);
            e.Texture = next;
        }
        _dirty = true;
    }

    public bool Remove(string id)
    {
        var e = Find(id);
        if (e == null) return false;
        _assets.Release(e.Texture);
        _elements.Remove(e);
        if (_pressed == e) _pressed = null;
        _dirty = true;
        return true;
    }

    public int Clear()
    {
        int n = _elements.Count;
        foreach (var e in _elements) _assets.Release(e.Texture);
        _elements.Clear();
        _pressed = null;
        _dirty = true;
        return n;
    }

    public void SetText(string id, string text) => Require(id).Text = text;

    public void SetValue(string id, float value) => Require(id).Value = Math.Clamp(value, 0f, 1f);

    public string Serialize() => JsonUtil.Write(w =>
    {
        w.WriteStartObject();
        w.WriteString("format", "onescript.ui");
        w.WriteNumber("version", 1);
        w.WriteVec2("reference", Reference);
        w.WriteStartArray("elements");
        foreach (var e in _elements)
        {
            w.WriteStartObject();
            e.Write(w);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    });

    public int Load(JsonElement root)
    {
        Clear();
        Reference = root.Vec2("reference", Reference);
        if (!root.Has("elements", out var list) || list.ValueKind != JsonValueKind.Array) throw new ArgumentException("El layout de UI necesita 'elements'");
        foreach (var item in list.EnumerateArray()) Create(item.Str("id"), UiElement.ParseKind(item.Str("type")), item);
        return _elements.Count;
    }

    float Layout(float width, float height)
    {
        float scale = MathF.Min(width / Reference.X, height / Reference.Y);
        for (int i = 0; i < _elements.Count; i++)
        {
            var e = _elements[i];
            var size = e.Size * scale;
            var pos = new Vector2(e.Anchor.X * width, e.Anchor.Y * height) + e.Offset * scale - size * e.Pivot;
            e.Rect = new Rectangle(pos.X, pos.Y, size.X, size.Y);
        }
        return scale;
    }

    public void Update(Vector2 viewSize)
    {
        PointerOverUi = false;
        if (!Visible || _elements.Count == 0) return;
        Layout(viewSize.X, viewSize.Y);
        var p = _input.PointerPosition;
        for (int i = 0; i < _elements.Count; i++)
        {
            var e = _elements[i];
            e.Hover = e.Visible && e.Kind == UiKind.Button && _input.PointerInside && Raylib.CheckCollisionPointRec(p, e.Rect);
            if (e.Hover) PointerOverUi = true;
        }
        if (_input.PointerPressed)
        {
            for (int i = _elements.Count - 1; i >= 0; i--)
            {
                if (!_elements[i].Hover) continue;
                _pressed = _elements[i];
                _pressed.Pressed = true;
                break;
            }
        }
        if (_input.PointerReleased && _pressed != null)
        {
            var e = _pressed;
            e.Pressed = false;
            _pressed = null;
            if (e.Hover)
            {
                e.Clicks++;
                _events.Emit(e.EventName, e);
                _events.Emit("ui:click", e);
            }
        }
    }

    public void Draw(RenderContext ctx)
    {
        if (!Visible || _elements.Count == 0) return;
        if (_dirty)
        {
            _sorted.Clear();
            _sorted.AddRange(_elements);
            _sorted.Sort((a, b) => a.Layer.CompareTo(b.Layer));
            _dirty = false;
        }
        float scale = Layout(ctx.Width, ctx.Height);
        for (int i = 0; i < _sorted.Count; i++)
        {
            var e = _sorted[i];
            if (!e.Visible) continue;
            var r = e.Rect;
            switch (e.Kind)
            {
                case UiKind.Panel:
                    Box(r, e.Background, e.Roundness);
                    if (e.Text.Length > 0) Label(e, r, scale);
                    break;
                case UiKind.Text:
                    Box(r, e.Background, e.Roundness);
                    Label(e, r, scale);
                    break;
                case UiKind.Bar:
                    Box(r, e.Background, e.Roundness);
                    if (e.Value > 0)
                    {
                        float pad = MathF.Max(2f, r.Height * 0.12f);
                        var fill = new Rectangle(r.X + pad, r.Y + pad, (r.Width - pad * 2) * e.Value, r.Height - pad * 2);
                        Box(fill, e.Fill, e.Roundness);
                    }
                    if (e.Text.Length > 0) Label(e, r, scale);
                    break;
                case UiKind.Image:
                    if (e.Texture != null)
                    {
                        var t = e.Texture.Texture;
                        Raylib.DrawTexturePro(t, new Rectangle(0, 0, t.Width, t.Height), r, Vector2.Zero, 0, e.Color);
                    }
                    else Box(r, e.Background, e.Roundness);
                    break;
                case UiKind.Button:
                    var bg = e.Pressed ? Tint(e.Background, 0.75f) : e.Hover ? Tint(e.Background, 1.18f) : e.Background;
                    Box(r, bg, e.Roundness);
                    Label(e, r, scale);
                    break;
            }
        }
    }

    static void Box(Rectangle r, Color c, float roundness)
    {
        if (c.A == 0 || r.Width <= 0 || r.Height <= 0) return;
        if (roundness > 0) Raylib.DrawRectangleRounded(r, roundness, 8, c);
        else Raylib.DrawRectangleRec(r, c);
    }

    static void Label(UiElement e, Rectangle r, float scale)
    {
        if (e.Text.Length == 0) return;
        int size = Math.Max(6, (int)(e.FontSize * scale));
        int w = Raylib.MeasureText(e.Text, size);
        float pad = 10 * scale;
        float x = e.Align switch
        {
            UiAlign.Left => r.X + pad,
            UiAlign.Right => r.X + r.Width - pad - w,
            _ => r.X + (r.Width - w) * 0.5f
        };
        float y = r.Y + (r.Height - size) * 0.5f;
        Raylib.DrawText(e.Text, (int)x, (int)y, size, e.Color);
    }

    static Color Tint(Color c, float f) =>
        new((byte)Math.Clamp(c.R * f, 0, 255), (byte)Math.Clamp(c.G * f, 0, 255), (byte)Math.Clamp(c.B * f, 0, 255), c.A);
}
