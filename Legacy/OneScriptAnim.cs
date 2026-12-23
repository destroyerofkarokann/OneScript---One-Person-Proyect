using System.Numerics;
using System.Text.Json;
using Raylib_cs;

namespace OneScript;

/// <summary>
/// Esqueleto de 6 piezas. Rotaciones en grados [x,y,z]; x negativo levanta una extremidad hacia delante.
/// </summary>
public sealed class OneScriptAnim
{
    record Part(string Name, Vector3 Pivot, Vector3 Offset, Vector3 Size, Color Color);
    record Step(Vector3[] Pose, float Duration, float Hold, float HitStop, bool Hit, float Lunge);
    public readonly record struct Result(bool Frozen, bool Hit, float Lunge);

    // El personaje mira a +Z, asi que su derecha es -X
    static readonly Part[] Parts =
    {
        new("Torso",     new(0, 0.8f, 0),       new(0, 0.35f, 0),  new(0.7f, 0.7f, 0.35f),    Color.Blue),
        new("Cabeza",    new(0, 1.5f, 0),       new(0, 0.25f, 0),  new(0.45f, 0.45f, 0.45f),  Color.Beige),
        new("Brazo_Izq", new(0.48f, 1.45f, 0),  new(0, -0.32f, 0), new(0.22f, 0.7f, 0.22f),   Color.Beige),
        new("Brazo_Der", new(-0.48f, 1.45f, 0), new(0, -0.32f, 0), new(0.22f, 0.7f, 0.22f),   Color.Beige),
        new("Pierna_Izq",new(0.19f, 0.8f, 0),   new(0, -0.4f, 0),  new(0.28f, 0.8f, 0.28f),   Color.DarkGray),
        new("Pierna_Der",new(-0.19f, 0.8f, 0),  new(0, -0.4f, 0),  new(0.28f, 0.8f, 0.28f),   Color.DarkGray),
    };

    // Movimientos por defecto, en el mismo formato que usa la API
    const string Defaults = """
    [
     {"name":"m1_1","steps":[{"pose":{"Brazo_Der":[-95,0,0],"Torso":[0,25,0]},"duration":0.08,"hold":0.08,"hit":true,"hitstop":0.06,"lunge":2}]},
     {"name":"m1_2","steps":[{"pose":{"Brazo_Izq":[-95,0,0],"Torso":[0,-25,0]},"duration":0.08,"hold":0.08,"hit":true,"hitstop":0.06,"lunge":2}]},
     {"name":"m1_3","steps":[{"pose":{"Pierna_Der":[40,0,0]},"duration":0.1},
                             {"pose":{"Pierna_Der":[-100,0,0],"Torso":[-12,0,0]},"duration":0.08,"hold":0.15,"hit":true,"hitstop":0.12,"lunge":3}]},
     {"name":"Z","steps":[{"pose":{"Brazo_Der":[60,0,0],"Torso":[0,-35,0]},"duration":0.12},
                          {"pose":{"Brazo_Der":[-90,0,0],"Torso":[0,30,0]},"duration":0.07,"hold":0.2,"hit":true,"hitstop":0.14,"lunge":8}]},
     {"name":"X","steps":[{"pose":{"Brazo_Der":[-170,0,0],"Brazo_Izq":[-170,0,0]},"duration":0.18,"hold":0.05},
                          {"pose":{"Brazo_Der":[-40,0,0],"Brazo_Izq":[-40,0,0],"Torso":[30,0,0]},"duration":0.07,"hold":0.25,"hit":true,"hitstop":0.15}]},
     {"name":"C","steps":[{"pose":{"Torso":[25,0,0],"Brazo_Der":[50,0,0],"Brazo_Izq":[50,0,0]},"duration":0.08,"hold":0.2,"lunge":14}]},
     {"name":"V","steps":[{"pose":{"Brazo_Der":[0,0,-90],"Brazo_Izq":[0,0,90]},"duration":0.15,"hold":0.1},
                          {"pose":{"Brazo_Der":[-90,0,0],"Brazo_Izq":[-90,0,0]},"duration":0.08,"hold":0.3,"hit":true,"hitstop":0.2}]}
    ]
    """;

    readonly Dictionary<string, Step[]> _moves = new(StringComparer.OrdinalIgnoreCase);
    Vector3[] _pose = new Vector3[6], _from = new Vector3[6];
    Step[]? _move;
    int _step, _combo;
    float _t, _hitStop, _walk, _comboWindow;
    bool _impacted;
    string? _queued;

    public string Current { get; private set; } = "idle";
    public bool Busy => _move != null;

    public OneScriptAnim()
    {
        using var doc = JsonDocument.Parse(Defaults);
        foreach (var m in doc.RootElement.EnumerateArray()) Define(m);
    }

    public string Define(JsonElement m)
    {
        string name = m.Str("name", "custom");
        if (!m.Has("steps", out var steps) || steps.GetArrayLength() is 0 or > 32)
            throw new ArgumentException("steps debe tener entre 1 y 32 elementos");
        _moves[name] = steps.EnumerateArray().Select(s =>
        {
            var pose = new Vector3[Parts.Length];
            if (s.Has("pose", out var po))
                foreach (var prop in po.EnumerateObject())
                {
                    int i = Array.FindIndex(Parts, p => p.Name.Equals(prop.Name, StringComparison.OrdinalIgnoreCase));
                    if (i < 0) throw new ArgumentException("Pieza desconocida: " + prop.Name);
                    pose[i] = prop.Value.ToVec();
                }
            return new Step(pose, Math.Clamp(s.Num("duration", 0.1f), 0.01f, 5), Math.Clamp(s.Num("hold"), 0, 5),
                            Math.Clamp(s.Num("hitstop"), 0, 0.5f), s.Flag("hit"), Math.Clamp(s.Num("lunge"), -20, 20));
        }).ToArray();
        return name;
    }

    /// <summary>Entrada del jugador: M1 encadena 3 golpes; se guarda una orden en cola.</summary>
    public void Trigger(string action)
    {
        if (Busy) { _queued = action; return; }
        if (action != "M1") { Play(action); return; }
        _combo = _comboWindow > 0 ? _combo % 3 + 1 : 1;
        Play("m1_" + _combo);
    }

    public void Play(string name)
    {
        if (!_moves.TryGetValue(name, out var move)) throw new KeyNotFoundException("Movimiento desconocido: " + name);
        _move = move;
        Current = name;
        _step = 0;
        StartStep();
    }

    void StartStep()
    {
        _t = 0;
        _impacted = false;
        _from = (Vector3[])_pose.Clone();
    }

    public Result Update(float dt, bool walking)
    {
        if (_hitStop > 0) { _hitStop -= dt; return new(true, false, 0); }
        _comboWindow -= dt;

        if (_move == null)
        {
            _walk = walking ? _walk + dt * 10 : 0;
            float swing = walking ? MathF.Sin(_walk) * 45 : 0;
            Span<float> target = stackalloc float[] { 0, 0, swing, -swing, -swing, swing };
            float blend = 1 - MathF.Exp(-15 * dt);
            for (int i = 0; i < _pose.Length; i++) _pose[i] = Vector3.Lerp(_pose[i], new(target[i], 0, 0), blend);
            Current = walking ? "walk" : "idle";
            return default;
        }

        var step = _move[_step];
        _t += dt;
        float a = Math.Clamp(_t / step.Duration, 0, 1);
        float eased = a * a * (3 - 2 * a);
        for (int i = 0; i < _pose.Length; i++) _pose[i] = Vector3.Lerp(_from[i], step.Pose[i], eased);

        bool hit = false;
        if (a >= 1 && !_impacted)
        {
            _impacted = true;
            _hitStop = step.HitStop;
            hit = step.Hit;
        }

        if (_t >= step.Duration + step.Hold)
        {
            if (++_step < _move.Length) StartStep();
            else
            {
                _move = null;
                _comboWindow = 0.6f;
                if (_queued is { } next) { _queued = null; Trigger(next); }
            }
        }
        return new(false, hit, step.Lunge);
    }

    public void Draw(Vector3 pos, float yaw)
    {
        for (int i = 0; i < Parts.Length; i++)
        {
            var p = Parts[i];
            // La parte superior hereda el giro del torso
            float twist = i is >= 1 and <= 3 ? _pose[0].Y : 0;
            Rlgl.PushMatrix();
            Rlgl.Translatef(pos.X, pos.Y, pos.Z);
            Rlgl.Rotatef(yaw + twist, 0, 1, 0);
            Rlgl.Translatef(p.Pivot.X, p.Pivot.Y, p.Pivot.Z);
            if (i != 0) Rlgl.Rotatef(_pose[i].Y, 0, 1, 0);
            Rlgl.Rotatef(_pose[i].Z, 0, 0, 1);
            Rlgl.Rotatef(_pose[i].X, 1, 0, 0);
            Raylib.DrawCubeV(p.Offset, p.Size, p.Color);
            Raylib.DrawCubeWiresV(p.Offset, p.Size, Color.Black);
            Rlgl.PopMatrix();
        }
    }
}
