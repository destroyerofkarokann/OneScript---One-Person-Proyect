using System.Numerics;
using System.Text.Json;
using Raylib_cs;

namespace OneScript.Core;

public enum BindingKind { Key, Mouse, PadButton, PadAxis }

public readonly record struct InputBinding(BindingKind Kind, int Code, float Sign, int Pad)
{
    public static InputBinding Parse(string text)
    {
        var parts = text.Trim().Split(':', 2);
        if (parts.Length != 2) throw new ArgumentException($"Binding no valido '{text}' (ej: key:W, mouse:Left, pad:RightFaceDown, padaxis:LeftX+)");
        string kind = parts[0].ToLowerInvariant(), code = parts[1].Trim();
        int pad = 0;
        if (kind.StartsWith("padaxis") && kind.Length > 7) { pad = int.Parse(kind[7..]); kind = "padaxis"; }
        else if (kind.StartsWith("pad") && kind != "padaxis" && kind.Length > 3) { pad = int.Parse(kind[3..]); kind = "pad"; }

        switch (kind)
        {
            case "key":
                return Enum.TryParse<KeyboardKey>(code, true, out var k)
                    ? new InputBinding(BindingKind.Key, (int)k, 1, 0)
                    : throw new ArgumentException($"Tecla desconocida '{code}'");
            case "mouse":
                return Enum.TryParse<MouseButton>(code, true, out var m)
                    ? new InputBinding(BindingKind.Mouse, (int)m, 1, 0)
                    : throw new ArgumentException($"Boton de mouse desconocido '{code}'");
            case "pad":
                return Enum.TryParse<GamepadButton>(code, true, out var b)
                    ? new InputBinding(BindingKind.PadButton, (int)b, 1, pad)
                    : throw new ArgumentException($"Boton de gamepad desconocido '{code}'");
            case "padaxis":
                float sign = 1;
                if (code.EndsWith('+')) code = code[..^1];
                else if (code.EndsWith('-')) { sign = -1; code = code[..^1]; }
                return Enum.TryParse<GamepadAxis>(code, true, out var a)
                    ? new InputBinding(BindingKind.PadAxis, (int)a, sign, pad)
                    : throw new ArgumentException($"Eje de gamepad desconocido '{code}'");
            default:
                throw new ArgumentException($"Tipo de binding desconocido '{parts[0]}'");
        }
    }

    public override string ToString() => Kind switch
    {
        BindingKind.Key => $"key:{(KeyboardKey)Code}",
        BindingKind.Mouse => $"mouse:{(MouseButton)Code}",
        BindingKind.PadButton => $"pad{(Pad > 0 ? Pad : "")}:{(GamepadButton)Code}",
        _ => $"padaxis{(Pad > 0 ? Pad : "")}:{(GamepadAxis)Code}{(Sign < 0 ? "-" : "+")}"
    };
}

public enum PlatformMode { PC, Mobile }

public enum TouchControlKind { Button, Joystick }

public sealed class TouchControl
{
    internal const int NoPointer = int.MinValue;

    public string Id = "";
    public TouchControlKind Kind;
    public Vector2 Anchor = new(0.5f, 0.5f);
    public float Radius = 0.08f;
    public string Input = "";
    public string AxisX = "";
    public string AxisY = "";
    public bool Floating;
    public Rectangle Zone = new(0, 0.35f, 0.5f, 0.65f);
    public string Label = "";
    public Color Color = new(255, 255, 255, 255);
    public bool Visible = true;

    internal int Pointer = NoPointer;
    internal Vector2 Center;
    internal Vector2 Knob;
    public bool Pressed { get; internal set; }
    public Vector2 Value { get; internal set; }

    public void Read(JsonElement j)
    {
        if (j.Has("type"))
            Kind = Enum.TryParse<TouchControlKind>(j.Str("type"), true, out var k) ? k : throw JsonUtil.Bad("type", "button o joystick");
        Anchor = j.Vec2("anchor", Anchor);
        Radius = Math.Clamp(j.Num("radius", Radius), 0.01f, 0.5f);
        Input = j.Str("input", Input);
        AxisX = j.Str("axisX", AxisX);
        AxisY = j.Str("axisY", AxisY);
        Floating = j.Flag("floating", Floating);
        Zone = j.Rect("zone", Zone);
        Label = j.Str("label", Label);
        Color = j.Col("color", Color);
        Visible = j.Flag("visible", Visible);
    }
}

public sealed class InputSystem
{
    const int MaxPointers = 10;
    const float Deadzone = 0.2f;

    sealed class ActionState
    {
        public readonly List<InputBinding> Bindings = new(2);
        public float Value, Touch;
        public bool Down, Prev;
    }

    sealed class AxisState
    {
        public string Negative = "", Positive = "";
        public readonly List<InputBinding> Analog = new(1);
        public float Value, Touch;
    }

    readonly Dictionary<string, ActionState> _actions = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, AxisState> _axes = new(StringComparer.OrdinalIgnoreCase);
    readonly List<TouchControl> _touch = new();
    readonly int[] _ptrId = new int[MaxPointers];
    readonly Vector2[] _ptrPos = new Vector2[MaxPointers];
    readonly bool[] _ptrInside = new bool[MaxPointers];
    int _ptrCount;
    Vector2 _viewSize = new(1280, 720);

    readonly Dictionary<string, (float Value, double Until)> _simulated = new(StringComparer.OrdinalIgnoreCase);

    public PlatformMode Platform = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() ? PlatformMode.Mobile : PlatformMode.PC;
    public bool Enabled = true;
    public bool TouchEnabled = true;
    public bool MouseEmulatesTouch = true;

    public IReadOnlyList<TouchControl> TouchControls => _touch;
    public IEnumerable<string> ActionNames => _actions.Keys;
    public IEnumerable<string> AxisNames => _axes.Keys;
    public Vector2 ViewSize => _viewSize;
    public Vector2 PointerPosition { get; private set; }
    public bool PointerInside { get; private set; }
    public bool PointerDown { get; private set; }
    public bool PointerPressed { get; private set; }
    public bool PointerReleased { get; private set; }
    public Vector2 MouseDelta { get; private set; }
    public Vector2 LookDelta { get; private set; }
    bool _cursorLocked;

    public bool CursorLocked
    {
        get => _cursorLocked;
        set
        {
            if (value == _cursorLocked) return;
            _cursorLocked = value;
            if (value) Raylib.DisableCursor();
            else Raylib.EnableCursor();
        }
    }

    void ReadPrimaryPointer(Rectangle viewport, Vector2 targetSize)
    {
        bool touch = Raylib.GetTouchPointCount() > 0;
        var raw = touch ? Raylib.GetTouchPosition(0) : Raylib.GetMousePosition();
        float sx = viewport.Width > 0 ? targetSize.X / viewport.Width : 1;
        float sy = viewport.Height > 0 ? targetSize.Y / viewport.Height : 1;
        PointerPosition = new Vector2((raw.X - viewport.X) * sx, (raw.Y - viewport.Y) * sy);
        PointerInside = Raylib.CheckCollisionPointRec(raw, viewport);
        bool prev = PointerDown;
        PointerDown = Enabled && (touch || Raylib.IsMouseButtonDown(MouseButton.Left));
        PointerPressed = PointerDown && !prev && PointerInside;
        PointerReleased = !PointerDown && prev;
    }

    public void Bind(string action, string binding) => Bind(action, InputBinding.Parse(binding));

    public void Bind(string action, InputBinding binding)
    {
        if (!_actions.TryGetValue(action, out var s)) _actions[action] = s = new ActionState();
        if (!s.Bindings.Contains(binding)) s.Bindings.Add(binding);
    }

    public void EnsureMovement(string axisX, string axisY, string jump)
    {
        if (!_axes.ContainsKey(axisX))
        {
            BindAll("motor_left", "key:A", "key:Left");
            BindAll("motor_right", "key:D", "key:Right");
            DefineAxis(axisX, "motor_left", "motor_right", "padaxis:LeftX+");
        }
        if (!_axes.ContainsKey(axisY))
        {
            BindAll("motor_back", "key:S", "key:Down");
            BindAll("motor_forward", "key:W", "key:Up");
            DefineAxis(axisY, "motor_back", "motor_forward", "padaxis:LeftY-");
        }
        if (!_actions.ContainsKey(jump)) BindAll(jump, "key:Space", "pad:RightFaceDown");
    }

    void BindAll(string action, params string[] bindings)
    {
        foreach (var b in bindings) Bind(action, b);
    }

    public void Simulate(string name, float value, float seconds)
    {
        if (!_actions.ContainsKey(name) && !_axes.ContainsKey(name))
            throw new KeyNotFoundException($"No existe la accion o eje '{name}' (acciones: {string.Join(", ", _actions.Keys)}; ejes: {string.Join(", ", _axes.Keys)})");
        _simulated[name] = (value, Raylib.GetTime() + seconds);
    }

    float Simulated(string name)
    {
        if (_simulated.Count == 0 || !_simulated.TryGetValue(name, out var s)) return 0;
        if (Raylib.GetTime() < s.Until) return s.Value;
        _simulated.Remove(name);
        return 0;
    }

    void ReadLook()
    {
        LookDelta = Vector2.Zero;
        if (!Enabled) return;
        if (_cursorLocked || (PointerInside && Raylib.IsMouseButtonDown(MouseButton.Right))) LookDelta = MouseDelta * 0.2f;
        if (!Raylib.IsGamepadAvailable(0)) return;
        var stick = new Vector2(Raylib.GetGamepadAxisMovement(0, GamepadAxis.RightX), Raylib.GetGamepadAxisMovement(0, GamepadAxis.RightY));
        if (stick.Length() > Deadzone) LookDelta += stick * 160f * MathF.Min(Raylib.GetFrameTime(), 0.1f);
    }

    public void Unbind(string action) => _actions.Remove(action);

    public void DefineAxis(string axis, string negativeAction, string positiveAction, params string[] analog)
    {
        var a = new AxisState { Negative = negativeAction, Positive = positiveAction };
        foreach (var b in analog) a.Analog.Add(InputBinding.Parse(b));
        _axes[axis] = a;
    }

    public void ClearMap()
    {
        _actions.Clear();
        _axes.Clear();
    }

    public void LoadMap(JsonElement map)
    {
        if (map.Flag("clear")) ClearMap();
        if (map.Has("actions", out var actions))
        {
            foreach (var p in actions.EnumerateObject())
            {
                _actions.Remove(p.Name);
                _actions[p.Name] = new ActionState();
                if (p.Value.ValueKind == JsonValueKind.String) Bind(p.Name, p.Value.GetString()!);
                else foreach (var b in p.Value.EnumerateArray()) Bind(p.Name, b.GetString() ?? "");
            }
        }
        if (map.Has("axes", out var axes))
        {
            foreach (var p in axes.EnumerateObject())
            {
                var analog = p.Value.Has("analog", out var an)
                    ? an.EnumerateArray().Select(x => x.GetString() ?? "").ToArray()
                    : Array.Empty<string>();
                DefineAxis(p.Name, p.Value.Str("negative"), p.Value.Str("positive"), analog);
            }
        }
    }

    public object Describe() => new
    {
        actions = _actions.ToDictionary(a => a.Key, a => a.Value.Bindings.Select(b => b.ToString()).ToArray()),
        axes = _axes.ToDictionary(a => a.Key, a => new
        {
            negative = a.Value.Negative,
            positive = a.Value.Positive,
            analog = a.Value.Analog.Select(b => b.ToString()).ToArray()
        })
    };

    public bool IsDown(string action) => _actions.TryGetValue(action, out var s) && s.Down;
    public bool WasPressed(string action) => _actions.TryGetValue(action, out var s) && s.Down && !s.Prev;
    public bool WasReleased(string action) => _actions.TryGetValue(action, out var s) && !s.Down && s.Prev;
    public float GetValue(string action) => _actions.TryGetValue(action, out var s) ? s.Value : 0;
    public float GetAxis(string axis) => _axes.TryGetValue(axis, out var a) ? a.Value : 0;

    public Vector2 GetVector(string axisX, string axisY)
    {
        var v = new Vector2(GetAxis(axisX), GetAxis(axisY));
        return v.LengthSquared() > 1 ? Vector2.Normalize(v) : v;
    }

    public TouchControl? FindTouch(string id)
    {
        for (int i = 0; i < _touch.Count; i++)
            if (_touch[i].Id == id) return _touch[i];
        return null;
    }

    public TouchControl AddTouch(TouchControl control)
    {
        if (string.IsNullOrWhiteSpace(control.Id)) throw new ArgumentException("El control tactil necesita 'id'");
        if (FindTouch(control.Id) != null) throw new InvalidOperationException($"Ya existe el control tactil '{control.Id}'");
        _touch.Add(control);
        return control;
    }

    public bool RemoveTouch(string id)
    {
        var c = FindTouch(id);
        return c != null && _touch.Remove(c);
    }

    public void ClearTouch() => _touch.Clear();

    public void Update(Rectangle viewport, Vector2 targetSize)
    {
        _viewSize = targetSize;
        foreach (var s in _actions.Values)
        {
            s.Prev = s.Down;
            s.Touch = 0;
        }
        foreach (var a in _axes.Values) a.Touch = 0;

        ReadPointers(viewport, targetSize);
        ReadPrimaryPointer(viewport, targetSize);
        MouseDelta = Enabled ? Raylib.GetMouseDelta() : Vector2.Zero;
        UpdateTouchControls();

        ReadLook();

        foreach (var (name, s) in _actions)
        {
            float v = MathF.Max(s.Touch, Simulated(name));
            if (Enabled)
                for (int i = 0; i < s.Bindings.Count; i++) v = MathF.Max(v, ReadButton(s.Bindings[i]));
            s.Value = v;
            s.Down = v > 0.5f;
        }

        foreach (var (name, a) in _axes)
        {
            float v = a.Touch + Simulated(name) + GetValue(a.Positive) - GetValue(a.Negative);
            if (Enabled)
                for (int i = 0; i < a.Analog.Count; i++) v += ReadAxis(a.Analog[i]);
            a.Value = Math.Clamp(v, -1f, 1f);
        }
    }

    static float ReadButton(in InputBinding b)
    {
        switch (b.Kind)
        {
            case BindingKind.Key: return Raylib.IsKeyDown((KeyboardKey)b.Code) ? 1 : 0;
            case BindingKind.Mouse: return Raylib.IsMouseButtonDown((MouseButton)b.Code) ? 1 : 0;
            case BindingKind.PadButton:
                return Raylib.IsGamepadAvailable(b.Pad) && Raylib.IsGamepadButtonDown(b.Pad, (GamepadButton)b.Code) ? 1 : 0;
            default:
                return MathF.Max(0, ReadAxis(b));
        }
    }

    static float ReadAxis(in InputBinding b)
    {
        if (b.Kind != BindingKind.PadAxis || !Raylib.IsGamepadAvailable(b.Pad)) return 0;
        float v = Raylib.GetGamepadAxisMovement(b.Pad, (GamepadAxis)b.Code);
        return MathF.Abs(v) < Deadzone ? 0 : v * b.Sign;
    }

    void ReadPointers(Rectangle viewport, Vector2 targetSize)
    {
        _ptrCount = 0;
        if (!TouchEnabled || Platform == PlatformMode.PC) return;
        float sx = viewport.Width > 0 ? targetSize.X / viewport.Width : 1;
        float sy = viewport.Height > 0 ? targetSize.Y / viewport.Height : 1;
        int n = Math.Min(Raylib.GetTouchPointCount(), MaxPointers);
        for (int i = 0; i < n; i++) AddPointer(Raylib.GetTouchPointId(i), Raylib.GetTouchPosition(i), viewport, sx, sy);
        if (n == 0 && MouseEmulatesTouch && Raylib.IsMouseButtonDown(MouseButton.Left))
            AddPointer(-1, Raylib.GetMousePosition(), viewport, sx, sy);
    }

    void AddPointer(int id, Vector2 screen, Rectangle viewport, float sx, float sy)
    {
        var local = new Vector2((screen.X - viewport.X) * sx, (screen.Y - viewport.Y) * sy);
        _ptrId[_ptrCount] = id;
        _ptrPos[_ptrCount] = local;
        _ptrInside[_ptrCount] = local.X >= 0 && local.Y >= 0 && local.X <= _viewSize.X && local.Y <= _viewSize.Y;
        _ptrCount++;
    }

    float RadiusPx(TouchControl c) => c.Radius * MathF.Min(_viewSize.X, _viewSize.Y);

    Vector2 Home(TouchControl c) => c.Anchor * _viewSize;

    int PointerIndex(int id)
    {
        for (int i = 0; i < _ptrCount; i++)
            if (_ptrId[i] == id) return i;
        return -1;
    }

    void UpdateTouchControls()
    {
        for (int i = 0; i < _touch.Count; i++)
        {
            var c = _touch[i];
            if (c.Pointer != TouchControl.NoPointer && (PointerIndex(c.Pointer) < 0 || !c.Visible))
            {
                c.Pointer = TouchControl.NoPointer;
                c.Pressed = false;
                c.Value = Vector2.Zero;
            }
            if (c.Pointer == TouchControl.NoPointer) c.Knob = c.Center = Home(c);
        }

        for (int p = 0; p < _ptrCount; p++)
        {
            if (!_ptrInside[p] || IsClaimed(_ptrId[p])) continue;
            var pos = _ptrPos[p];
            for (int i = _touch.Count - 1; i >= 0; i--)
            {
                var c = _touch[i];
                if (!c.Visible || c.Pointer != TouchControl.NoPointer) continue;
                if (!Hits(c, pos)) continue;
                c.Pointer = _ptrId[p];
                if (c.Kind == TouchControlKind.Joystick && c.Floating) c.Center = pos;
                break;
            }
        }

        for (int i = 0; i < _touch.Count; i++)
        {
            var c = _touch[i];
            if (c.Pointer == TouchControl.NoPointer) continue;
            var pos = _ptrPos[PointerIndex(c.Pointer)];
            float r = RadiusPx(c);
            if (c.Kind == TouchControlKind.Button)
            {
                c.Pressed = Vector2.Distance(pos, c.Center) <= r * 1.3f;
                c.Value = new Vector2(c.Pressed ? 1 : 0, 0);
            }
            else
            {
                var d = (pos - c.Center) / MathF.Max(r, 1);
                if (d.LengthSquared() > 1) d = Vector2.Normalize(d);
                c.Knob = c.Center + d * r;
                c.Pressed = true;
                c.Value = new Vector2(d.X, -d.Y);
                if (c.AxisX.Length > 0 && _axes.TryGetValue(c.AxisX, out var ax)) ax.Touch += c.Value.X;
                if (c.AxisY.Length > 0 && _axes.TryGetValue(c.AxisY, out var ay)) ay.Touch += c.Value.Y;
            }
            if (c.Pressed && c.Input.Length > 0 && _actions.TryGetValue(c.Input, out var s)) s.Touch = 1;
        }
    }

    bool IsClaimed(int pointer)
    {
        for (int i = 0; i < _touch.Count; i++)
            if (_touch[i].Pointer == pointer) return true;
        return false;
    }

    bool Hits(TouchControl c, Vector2 pos)
    {
        float r = RadiusPx(c);
        if (c.Kind == TouchControlKind.Joystick && c.Floating)
        {
            var z = new Rectangle(c.Zone.X * _viewSize.X, c.Zone.Y * _viewSize.Y, c.Zone.Width * _viewSize.X, c.Zone.Height * _viewSize.Y);
            return Raylib.CheckCollisionPointRec(pos, z);
        }
        return Vector2.Distance(pos, Home(c)) <= r * (c.Kind == TouchControlKind.Joystick ? 1.3f : 1f);
    }

    public void DrawTouchControls()
    {
        if (Platform == PlatformMode.PC) return;
        for (int i = 0; i < _touch.Count; i++)
        {
            var c = _touch[i];
            if (!c.Visible) continue;
            float r = RadiusPx(c);
            var col = c.Color;
            if (c.Kind == TouchControlKind.Button)
            {
                Raylib.DrawCircleV(c.Center, r, Fade(col, c.Pressed ? 0.55f : 0.25f));
                Raylib.DrawCircleLines((int)c.Center.X, (int)c.Center.Y, r, Fade(col, 0.8f));
                if (c.Label.Length > 0)
                {
                    int size = Math.Max(10, (int)(r * 0.6f));
                    int w = Raylib.MeasureText(c.Label, size);
                    Raylib.DrawText(c.Label, (int)(c.Center.X - w / 2f), (int)(c.Center.Y - size / 2f), size, Fade(col, 0.95f));
                }
            }
            else
            {
                Raylib.DrawCircleV(c.Center, r, Fade(col, 0.18f));
                Raylib.DrawCircleLines((int)c.Center.X, (int)c.Center.Y, r, Fade(col, 0.6f));
                Raylib.DrawCircleV(c.Knob, r * 0.45f, Fade(col, c.Pressed ? 0.7f : 0.45f));
            }
        }
    }

    static Color Fade(Color c, float alpha) => new(c.R, c.G, c.B, (byte)(c.A * Math.Clamp(alpha, 0, 1)));
}
