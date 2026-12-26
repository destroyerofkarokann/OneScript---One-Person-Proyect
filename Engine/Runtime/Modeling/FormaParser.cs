using System.Globalization;
using System.Numerics;
using OneScript.Core;

namespace OneScript.Modeling;

public sealed class FormaParser
{
    public const string Prefix = "forma:";
    const int MaxLength = 32_000, MaxDepth = 48, MaxOps = 1024;

    sealed record Op(string Name, string Signature, string Help, Func<Forma?, Args, Forma> Run)
    {
        public string[] Params { get; } = Signature.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    public sealed record OpInfo(string Name, string Signature, string Help, bool Primitive);

    static readonly Dictionary<string, Op> Shapes = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, Op> Pipes = new(StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<OpInfo> Operations =>
        Shapes.Where(p => p.Key == p.Value.Name).Select(p => new OpInfo(p.Key, p.Value.Signature, p.Value.Help, true))
            .Concat(Pipes.Where(p => p.Key == p.Value.Name).Select(p => new OpInfo(p.Key, p.Value.Signature, p.Value.Help, false)));

    static FormaParser()
    {
        Shape("box", "w h d", "Caja centrada; box(1) es un cubo", a => { float w = a.Num("w", 1f), h = a.Num("h", w); return Forma.Box(w, h, a.Num("d", w)); });
        Shape("sphere", "r segments", "Esfera", a => Forma.Sphere(a.Num("r", 0.5f), a.Int("segments", 24)));
        Shape("cylinder", "r h top segments", "Cilindro vertical; top = radio superior", a => Forma.Cylinder(a.Num("r", 0.5f), a.Num("h", 1f), a.Has("top") ? a.Num("top", 0) : null, a.Int("segments", 24)));
        Shape("cone", "r h top segments", "Cono", a => Forma.Cone(a.Num("r", 0.5f), a.Num("h", 1f), a.Num("top", 0f), a.Int("segments", 24)));
        Shape("torus", "r tube segments sides", "Toro acostado", a => Forma.Torus(a.Num("r", 0.5f), a.Num("tube", 0.15f), a.Int("segments", 32), a.Int("sides", 16)));
        Shape("prism", "sides r h top", "Prisma regular", a => Forma.Prism(a.Int("sides", 6), a.Num("r", 0.5f), a.Num("h", 1f), a.Has("top") ? a.Num("top", 0) : null));
        Shape("capsule", "r h segments", "Capsula vertical; h es el alto total", a => Forma.Capsule(a.Num("r", 0.3f), a.Num("h", 1.2f), a.Int("segments", 20)));
        Shape("lathe", "profile segments angle", "Revolucion de profile=[[radio,altura],...] alrededor de Y", a => Forma.Lathe(a.Points2("profile"), a.Int("segments", 32), a.Num("angle", 360f)));
        Shape("sweep", "path section r curve steps scale twist closed segments", "Extruye section (circle|square|hex|triangle|flat o [[x,y],...]) por path=[[x,y,z],...]; curve=catmull|bezier|linear, scale=[1,0.2], twist en grados", Sweep);
        Shape("group", "...", "Junta piezas sin booleana", a => Forma.Group(a.Rest()));

        Pipe("move", "x y z", "Mueve", (f, a) => f.Move(a.Vec(0f)));
        Pipe("rotate", "x y z", "Rota en grados", (f, a) => { var v = a.Vec(0f); return f.Rotate(v.X, v.Y, v.Z); });
        Pipe("scale", "x y z", "Escala; un solo valor es uniforme", (f, a) => { var v = a.Has("y") || a.Has("z") ? a.Vec(1f) : new Vector3(a.Num("x", 1f)); return f.Scale(v.X, v.Y, v.Z); });
        Pipe("mirror", "axis side", "Corta en el plano del eje, refleja y suelda; side=positive|negative es el lado que se conserva",
            (f, a) => f.Mirror(a.Str("axis", "x") is { Length: 1 } s ? s[0] : '?', a.Choice("side", "positive", "negative") == 0));
        Pipe("bevel", "amount select segments angle", "Bisela aristas reales; segments 1 a 3 redondea", (f, a) => f.Bevel(a.Need("amount"), a.Str("select", "edges"), a.Int("segments", 1), a.Num("angle", FormaMesh.SharpAngle)));
        Pipe("shell", "thickness open outer", "Ahueca; open=top quita esas caras; outer = grosor hacia afuera", (f, a) => f.Shell(a.Need("thickness"), a.Has("open") ? a.Str("open", "") : null, a.Num("outer", 0f)));
        Pipe("inset", "amount select depth", "Encoge caras hacia dentro; depth las hunde o levanta", (f, a) => f.Inset(a.Need("amount"), a.Str("select", "top"), a.Num("depth", 0f)));
        Pipe("extrude", "amount select scale", "Extruye caras; negativo hunde", (f, a) => f.Extrude(a.Need("amount"), a.Str("select", "top"), a.Num("scale", 1f)));
        Pipe("subdivide", "levels crease", "Catmull-Clark; crease = angulo desde el que una arista queda dura", (f, a) => f.Subdivide(a.Int("levels", 1), a.Num("crease", 0f)));
        Pipe("crease", "select sharpness", "Marca aristas duras para subdivide", (f, a) => f.Crease(a.Str("select", "edges"), a.Num("sharpness", 100f)));
        Pipe("union", "...", "Booleana: suma", (f, a) => a.Rest().Aggregate(f, (x, y) => x.Union(y)));
        Pipe("cut", "...", "Booleana: resta", (f, a) => a.Rest().Aggregate(f, (x, y) => x.Subtract(y)));
        Pipe("intersect", "...", "Booleana: interseccion", (f, a) => a.Rest().Aggregate(f, (x, y) => x.Intersect(y)));
        Pipe("add", "...", "Agrega piezas sin booleana", (f, a) => a.Rest().Aggregate(f, (x, y) => x.Add(y)));
        Pipe("color", "hex select", "Pinta caras: color(#C0392B, top)", (f, a) => f.Color(a.Str("hex", "#C8C8C8"), a.Str("select", "all")));
        Pipe("smooth", "angle", "Angulo maximo de sombreado suave; 0 = facetado", (f, a) => f.Smooth(a.Need("angle")));
        Pipe("uv", "mode scale", "auto, triplanar, cylindrical o none", (f, a) => f.Uv((UvMode)a.Choice("mode", "auto", "triplanar", "cylindrical", "none"), a.Num("scale", 1f)));
        Pipe("ao", "strength curvature", "Oclusion y curvatura en colores de vertice (0 a 1)", (f, a) => f.Occlusion(a.Num("strength", 0.45f), a.Num("curvature", 0.12f)));

        Shapes["cube"] = Shapes["box"];
        Shapes["revolve"] = Shapes["lathe"];
        Pipes["subtract"] = Pipes["cut"];
        Pipes["paint"] = Pipes["material"] = Pipes["color"];
        Pipes["subdiv"] = Pipes["subdivide"];
    }

    static void Shape(string name, string signature, string help, Func<Args, Forma> run) => Shapes[name] = new Op(name, signature, help, (_, a) => run(a));

    static void Pipe(string name, string signature, string help, Func<Forma, Args, Forma> run) => Pipes[name] = new Op(name, signature, help, (f, a) => run(f!, a));

    static Forma Sweep(Args a)
    {
        var curve = (PathCurve)a.Choice("curve", "catmull", "bezier", "linear");
        float r = a.Num("r", 0.1f);
        var section = a.IsList("section") ? a.Points2("section") : FormaShapes.Section(a.Str("section", "circle").ToLowerInvariant(), r > 0 ? r : throw JsonUtil.Bad("r", "mayor que 0"), Math.Clamp(a.Int("segments", 12), 3, 64));
        return Forma.Sweep(section, a.Points3("path"), curve, a.Int("steps", 8), a.Numbers("scale"), a.Num("twist", 0f), a.Flag("closed"));
    }

    sealed class Args
    {
        readonly Op _op;
        readonly Dictionary<string, object> _named = new(StringComparer.OrdinalIgnoreCase);
        readonly List<object> _rest = new();

        public Args(Op op, List<object> positional, Dictionary<string, object> named)
        {
            _op = op;
            if (op.Params is ["..."])
            {
                if (named.Count > 0) throw new ArgumentException($"{op.Name} no acepta parametros con nombre");
                _rest = positional;
                return;
            }
            if (positional is [List<object> { Count: > 1 } list] && op.Params.Length >= 3 && op.Params[0] is "x" or "w" && list.TrueForAll(v => v is double)) positional = list;
            if (positional.Count > op.Params.Length) throw new ArgumentException($"{op.Name} acepta {op.Params.Length} valores ({op.Signature}) y recibio {positional.Count}");
            for (int i = 0; i < positional.Count; i++) _named[op.Params[i]] = positional[i];
            foreach (var (k, v) in named)
            {
                string key = Resolve(op, k);
                if (!_named.TryAdd(key, v)) throw new ArgumentException($"{op.Name}: '{key}' esta repetido");
            }
        }

        static string Resolve(Op op, string name)
        {
            foreach (var p in op.Params)
                if (string.Equals(p, name, StringComparison.OrdinalIgnoreCase)) return p;
            string alias = name.ToLowerInvariant() switch
            {
                "radius" or "radio" => "r",
                "height" or "alto" => "h",
                "width" when op.Params.Contains("w") => "w",
                "width" => "amount",
                "depth" => "d",
                "radiustop" or "top_radius" => "top",
                "faces" or "edges" => "select",
                "distance" or "size" => "amount",
                "seg" => "segments",
                "color" => "hex",
                "points" => op.Params.Contains("path") ? "path" : "profile",
                _ => ""
            };
            if (alias.Length > 0 && op.Params.Contains(alias)) return alias;
            throw new ArgumentException($"{op.Name} no tiene el parametro '{name}' (usa: {op.Signature})");
        }

        public bool Has(string name) => _named.ContainsKey(name);
        public bool IsList(string name) => _named.TryGetValue(name, out var v) && v is List<object>;

        Exception Bad(string name, string expected) => new ArgumentException($"{_op.Name}: '{name}' debe ser {expected}");

        public float Num(string name, float def)
        {
            if (!_named.TryGetValue(name, out var v)) return def;
            return v is double d ? (float)d : throw Bad(name, "numero");
        }

        public float Need(string name) => Has(name) ? Num(name, 0f) : throw new ArgumentException($"{_op.Name}: falta '{name}' ({_op.Signature})");

        public int Int(string name, int def)
        {
            float v = Num(name, def);
            return v == MathF.Floor(v) ? (int)v : throw Bad(name, "entero");
        }

        public string Str(string name, string def)
        {
            if (!_named.TryGetValue(name, out var v)) return def;
            return v is string s ? s : throw Bad(name, "texto");
        }

        public bool Flag(string name) => _named.TryGetValue(name, out var v) && (v is string s ? s.ToLowerInvariant() switch { "true" => true, "false" => false, _ => throw Bad(name, "true o false") } : throw Bad(name, "true o false"));

        public int Choice(string name, params string[] options)
        {
            string s = Str(name, options[0]).ToLowerInvariant();
            int i = Array.IndexOf(options, s);
            return i >= 0 ? i : throw Bad(name, string.Join(", ", options));
        }

        public Vector3 Vec(float def) => new(Num("x", def), Num("y", def), Num("z", def));

        List<object> List(string name) => _named.TryGetValue(name, out var v) ? v as List<object> ?? throw Bad(name, "una lista") : throw new ArgumentException($"{_op.Name}: falta '{name}' ({_op.Signature})");

        float[] Tuple(object v, string name, int size) =>
            v is List<object> l && l.Count == size && l.TrueForAll(x => x is double) ? l.ConvertAll(x => (float)(double)x).ToArray() : throw Bad(name, size == 2 ? "[[x,y], ...]" : "[[x,y,z], ...]");

        public Vector2[] Points2(string name) => List(name).ConvertAll(v => { var t = Tuple(v, name, 2); return new Vector2(t[0], t[1]); }).ToArray();

        public Vector3[] Points3(string name) => List(name).ConvertAll(v => { var t = Tuple(v, name, 3); return new Vector3(t[0], t[1], t[2]); }).ToArray();

        public float[]? Numbers(string name)
        {
            if (!_named.TryGetValue(name, out var v)) return null;
            if (v is double d) return new[] { 1f, (float)d };
            return v is List<object> l && l.TrueForAll(x => x is double) ? l.ConvertAll(x => (float)(double)x).ToArray() : throw Bad(name, "numero o [inicio, ..., fin]");
        }

        public Forma[] Rest()
        {
            if (_rest.Count == 0) throw new ArgumentException($"{_op.Name} necesita al menos una pieza, p. ej. {_op.Name}(box(1))");
            return _rest.ConvertAll(v => v as Forma ?? throw new ArgumentException($"{_op.Name} solo acepta piezas, p. ej. {_op.Name}(cylinder(0.2, 2) | move(0,1,0))")).ToArray();
        }
    }

    readonly string _s;
    readonly Dictionary<string, Forma> _vars = new(StringComparer.OrdinalIgnoreCase);
    int _i, _depth, _ops;

    FormaParser(string text) => _s = text;

    public static Forma Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("La forma esta vacia; ejemplo: box(2,1,1) | bevel(0.05)");
        if (text.Length > MaxLength) throw new ArgumentException($"La forma supera {MaxLength} caracteres");
        return new FormaParser(text).Program();
    }

    Exception Error(string message, int at = -1)
    {
        if (at < 0) at = _i;
        at = Math.Min(at, _s.Length);
        int line = 1, col = 1;
        for (int i = 0; i < at; i++)
        {
            col++;
            if (_s[i] != '\n') continue;
            line++;
            col = 1;
        }
        return new ArgumentException($"Forma, linea {line}, columna {col}: {message}");
    }

    char Peek() => _i < _s.Length ? _s[_i] : '\0';

    void Space(bool lines)
    {
        while (_i < _s.Length)
        {
            char c = _s[_i];
            if (c == '/' && _i + 1 < _s.Length && _s[_i + 1] == '/')
            {
                while (_i < _s.Length && _s[_i] != '\n') _i++;
                continue;
            }
            if (c is '\n' or ';' && !lines) return;
            if (!char.IsWhiteSpace(c)) return;
            _i++;
        }
    }

    bool Take(char c)
    {
        int from = _i;
        Space(true);
        if (Peek() == c)
        {
            _i++;
            return true;
        }
        _i = from;
        return false;
    }

    void Expect(char c)
    {
        if (Take(c)) return;
        Space(true);
        throw Error(_i >= _s.Length ? $"falta '{c}' al final" : $"se esperaba '{c}' y hay '{Peek()}'");
    }

    string Word()
    {
        int from = _i;
        while (_i < _s.Length && (char.IsLetterOrDigit(_s[_i]) || _s[_i] == '_')) _i++;
        return _s[from.._i];
    }

    Forma Program()
    {
        Forma? result = null, last = null;
        while (true)
        {
            Space(true);
            while (Peek() == ';')
            {
                _i++;
                Space(true);
            }
            if (_i >= _s.Length) break;
            int from = _i;
            string name = char.IsLetter(Peek()) ? Word() : "";
            Space(false);
            if (name.Length > 0 && Peek() == '=')
            {
                _i++;
                if (Shapes.ContainsKey(name)) throw Error($"'{name}' es una primitiva; usa otro nombre", from);
                _vars[name] = last = Pipeline();
            }
            else
            {
                _i = from;
                var piece = Pipeline();
                result = result == null ? piece : result.Add(piece);
            }
            Space(false);
            if (_i < _s.Length && Peek() is not ('\n' or ';')) throw Error($"sobra '{Peek()}'; separa las piezas con una linea nueva o ';'");
        }
        return result ?? last ?? throw new ArgumentException("La forma no contiene piezas");
    }

    Forma Pipeline()
    {
        if (++_depth > MaxDepth) throw Error("demasiados niveles anidados");
        Space(true);
        int at = _i;
        Forma f;
        if (Take('('))
        {
            f = Pipeline();
            Expect(')');
        }
        else
        {
            string name = char.IsLetter(Peek()) ? Word() : throw Error(_i >= _s.Length ? "falta una pieza" : $"se esperaba una pieza y hay '{Peek()}'");
            Space(false);
            if (Peek() != '(')
                f = _vars.TryGetValue(name, out var v) ? v
                    : throw Error(Shapes.ContainsKey(name) ? $"'{name}' necesita parentesis: {name}(...)" : $"'{name}' no esta definido", at);
            else if (Shapes.TryGetValue(name, out var op)) f = Call(op, null, at);
            else throw Error(Pipes.ContainsKey(name) ? $"'{name}' modifica una pieza: pieza | {name}(...)" : $"primitiva desconocida '{name}' (usa {string.Join(", ", Operations.Where(o => o.Primitive).Select(o => o.Name))})", at);
        }
        while (Take('|'))
        {
            Space(true);
            at = _i;
            string name = Word();
            if (!Pipes.TryGetValue(name, out var op)) throw Error($"operacion desconocida '{name}' (usa {string.Join(", ", Operations.Where(o => !o.Primitive).Select(o => o.Name))})", at);
            f = Call(op, f, at);
        }
        _depth--;
        return f;
    }

    Forma Call(Op op, Forma? input, int at)
    {
        if (++_ops > MaxOps) throw Error($"la forma supera {MaxOps} operaciones", at);
        Expect('(');
        var positional = new List<object>();
        var named = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (!Take(')'))
        {
            do
            {
                Space(true);
                int from = _i;
                if (char.IsLetter(Peek()))
                {
                    string key = Word();
                    Space(true);
                    if (Peek() == '=')
                    {
                        _i++;
                        if (!named.TryAdd(key, Value())) throw Error($"'{key}' esta repetido", from);
                        continue;
                    }
                    _i = from;
                }
                if (named.Count > 0) throw Error("los valores sin nombre van antes que los que tienen nombre", from);
                positional.Add(Value());
            } while (Take(','));
            Expect(')');
        }
        try { return op.Run(input, new Args(op, positional, named)); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException && !ex.Message.StartsWith("Forma, linea")) { throw Error(ex.Message, at); }
    }

    object Value()
    {
        Space(true);
        char c = Peek();
        int from = _i;
        if (c == '[')
        {
            if (++_depth > MaxDepth) throw Error("demasiados niveles anidados");
            _i++;
            var list = new List<object>();
            if (!Take(']'))
            {
                do list.Add(Value());
                while (Take(','));
                Expect(']');
            }
            _depth--;
            return list;
        }
        if (c is '"' or '\'')
        {
            int end = _s.IndexOf(c, _i + 1);
            if (end < 0) throw Error("falta cerrar las comillas");
            _i = end + 1;
            return _s[(from + 1)..end];
        }
        if (c == '#')
        {
            _i++;
            Word();
            return _s[from.._i];
        }
        if (char.IsDigit(c) || c is '-' or '+' or '.')
        {
            _i++;
            while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] == '.' || _s[_i] is 'e' or 'E' || (_s[_i] is '-' or '+' && _s[_i - 1] is 'e' or 'E'))) _i++;
            if (!double.TryParse(_s[from.._i], NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || Math.Abs(d) > 1e5) throw Error($"numero invalido '{_s[from.._i]}'", from);
            return d;
        }
        if (c == '(') return Pipeline();
        if (!char.IsLetter(c)) throw Error(_i >= _s.Length ? "falta un valor" : $"valor inesperado '{c}'");
        string word = Word();
        Space(true);
        bool piece = Peek() == '(' || Peek() == '|' || _vars.ContainsKey(word);
        if (!piece) return word;
        _i = from;
        return Pipeline();
    }
}
