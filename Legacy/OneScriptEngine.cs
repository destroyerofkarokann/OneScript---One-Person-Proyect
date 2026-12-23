using System.Collections.Concurrent;
using System.Net;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Raylib_cs;
using SharpGLTF.Schema2;

namespace OneScript;

public static class Log
{
    public record Entry(long Id, string Time, string Level, string Message);
    static readonly ConcurrentQueue<Entry> Entries = new();
    static long _id;

    public static void Info(string m) => Add("info", m);
    public static void Warn(string m) => Add("warn", m);
    public static void Error(string m) => Add("error", m);

    static void Add(string level, string m)
    {
        var e = new Entry(Interlocked.Increment(ref _id), DateTime.Now.ToString("HH:mm:ss.fff"), level, m);
        Entries.Enqueue(e);
        while (Entries.Count > 500) Entries.TryDequeue(out _);
        Console.WriteLine($"[{e.Time}] {level}: {m}");
    }

    public static Entry[] Since(long id, string? level) =>
        Entries.Where(e => e.Id > id && (level == null || e.Level == level)).ToArray();
}

/// <summary>Lectura tolerante de parámetros JSON.</summary>
public static class Json
{
    public static bool Has(this JsonElement e, string k, out JsonElement v)
    {
        v = default;
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out v);
    }
    public static string Str(this JsonElement e, string k, string def = "") =>
        e.Has(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : def;
    public static float Num(this JsonElement e, string k, float def = 0) =>
        e.Has(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : def;
    public static bool Flag(this JsonElement e, string k, bool def = false) =>
        e.Has(k, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : def;
    public static Vector3 ToVec(this JsonElement a) => new(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle());
    public static Vector3 Vec(this JsonElement e, string k, Vector3 def) => e.Has(k, out var v) ? v.ToVec() : def;

    public static Color Hex(this JsonElement e, string k, Color def)
    {
        string s = e.Str(k).TrimStart('#');
        if (s.Length != 6 || !uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out uint c)) return def;
        return new Color((byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)255);
    }
}

/// <summary>Servidor HTTP local. Nunca toca Raylib: encola órdenes para el hilo principal.</summary>
public sealed class CommandServer : IDisposable
{
    public record Request(JsonElement Body, TaskCompletionSource<object> Reply);
    public readonly ConcurrentQueue<Request> Queue = new();
    readonly HttpListener _http = new();

    public CommandServer(int port)
    {
        _http.Prefixes.Add($"http://localhost:{port}/");
        try
        {
            _http.Start();
            _ = Task.Run(Loop);
            Log.Info($"API en http://localhost:{port}");
        }
        catch (HttpListenerException ex) { Log.Error("No se pudo abrir el servidor: " + ex.Message); }
    }

    async Task Loop()
    {
        while (_http.IsListening)
        {
            try
            {
                var ctx = await _http.GetContextAsync();
                _ = Task.Run(() => Handle(ctx));
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }
        }
    }

    async Task Handle(HttpListenerContext ctx)
    {
        object result;
        int status = 200;
        try
        {
            var req = ctx.Request;
            // Los navegadores mandan Origin: se rechaza para que una web no pueda controlar el motor.
            if (req.Headers["Origin"] != null) { status = 403; throw new InvalidOperationException("Origin no permitido"); }
            if (req.ContentLength64 > 1_000_000) { status = 413; throw new InvalidOperationException("Cuerpo demasiado grande"); }

            string body;
            if (req.HttpMethod == "POST")
            {
                using var reader = new StreamReader(req.InputStream, Encoding.UTF8);
                body = await reader.ReadToEndAsync();
            }
            else
            {
                string cmd = req.Url!.AbsolutePath.Trim('/') switch { "logs" => "get_logs", "state" => "get_state", _ => "help" };
                body = $"{{\"cmd\":\"{cmd}\"}}";
            }

            using var doc = JsonDocument.Parse(body);
            var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            Queue.Enqueue(new Request(doc.RootElement.Clone(), tcs));
            result = new { ok = true, data = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(15)) };
        }
        catch (Exception ex)
        {
            if (status == 200) status = 400;
            Log.Error(ex.Message);
            result = new { ok = false, error = ex.Message };
        }

        try
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(result);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        }
        catch (Exception ex) { Log.Warn("Cliente desconectado: " + ex.Message); }
    }

    public void Dispose() => _http.Close();
}

public sealed class Entity
{
    public required string Name;
    public required string Type;          // box | dummy | model | mesh
    public Vector3 Pos;
    public Vector3 Size = Vector3.One;   // solo box/dummy
    public float Scale = 1, Flash;
    public bool Solid = true;
    public Color Color = Color.Gray;
    public Model? Model;
    public Model? Outline;
    public BoundingBox Local;            // AABB local del modelo

    public BoundingBox Bounds => Model == null
        ? new BoundingBox(Pos - Size / 2, Pos + Size / 2)
        : new BoundingBox(Pos + Local.Min * Scale, Pos + Local.Max * Scale);

    public void Draw()
    {
        if (Model is { } m)
        {
            Raylib.DrawModel(m, Pos, Scale, Flash > 0 ? Color.Red : Color.White);
            if (Outline is { } o) OneScriptMesh.DrawOutline(o, Pos, Scale);
        }
        else
        {
            Raylib.DrawCubeV(Pos, Size, Flash > 0 ? Color.White : Color);
            Raylib.DrawCubeWiresV(Pos, Size, Color.Black);
        }
    }

    public void Unload()
    {
        if (Model is { } m) Raylib.UnloadModel(m);
        if (Outline is { } o) Raylib.UnloadModel(o);
    }
}

public sealed class OneScriptEngine : IDisposable
{
    const int MaxEntities = 500;
    static readonly Vector3 PlayerSize = new(0.8f, 2f, 0.8f);
    static readonly string[] Actions = { "Z", "X", "C", "V", "jump", "M1" };

    readonly string _assets;
    readonly CommandServer _server;
    readonly OneScriptAnim _anim = new();
    readonly Dictionary<string, Entity> _entities = new();
    readonly List<(string Path, TaskCompletionSource<object> Reply)> _shots = new();

    Vector3 _player;                 // posición de los pies
    float _velY, _playerYaw, _camYaw = 180, _camPitch = 20, _camDist = 9;
    bool _grounded = true;
    Camera3D _camera = new() { Up = Vector3.UnitY, FovY = 55, Projection = CameraProjection.Perspective };

    // Entrada híbrida + IA
    readonly HashSet<string> _held = new(), _prevHeld = new(), _pressed = new();
    Vector2 _stick;
    Vector3 _aiMove;
    float _aiTime;

    public OneScriptEngine(string assets, int port)
    {
        _assets = assets;
        Directory.CreateDirectory(_assets);
        Raylib.SetConfigFlags(ConfigFlags.Msaa4xHint | ConfigFlags.ResizableWindow);
        Raylib.InitWindow(1280, 720, "OneScript");
        if (!Raylib.IsWindowReady()) throw new InvalidOperationException("No se pudo crear la ventana OpenGL");
        Raylib.SetTargetFPS(60);
        _server = new CommandServer(port);

        Add(new Entity { Name = "muro", Type = "box", Pos = new(4, 1, 4), Size = new(2, 2, 2), Color = Color.Brown });
        Add(new Entity { Name = "dummy", Type = "dummy", Pos = new(0, 1, 4), Size = new(0.9f, 2, 0.9f), Color = Color.Maroon });
        Log.Info("Assets: " + _assets);
    }

    public void Run()
    {
        while (!Raylib.WindowShouldClose())
        {
            float dt = MathF.Min(Raylib.GetFrameTime(), 1f / 30);
            ProcessCommands();       // antes de BeginDrawing: puede renderizar a textura
            ReadInput(dt);
            Update(dt);
            Draw();
        }
    }

    // ---------- Entrada ----------
    static (string Id, Vector2 Pos, float R)[] Buttons()
    {
        float w = Raylib.GetScreenWidth(), h = Raylib.GetScreenHeight();
        return new (string, Vector2, float)[]
        {
            ("M1", new(w - 90, h - 90), 55), ("jump", new(w - 215, h - 65), 42),
            ("Z", new(w - 300, h - 150), 34), ("X", new(w - 235, h - 180), 34),
            ("C", new(w - 160, h - 210), 34), ("V", new(w - 75, h - 215), 34),
        };
    }

    void ReadInput(float dt)
    {
        _prevHeld.Clear();
        _prevHeld.UnionWith(_held);
        _held.Clear();
        _stick = Vector2.Zero;

        var pointers = new List<Vector2>();
        int touches = Raylib.GetTouchPointCount();
        for (int i = 0; i < touches; i++) pointers.Add(Raylib.GetTouchPosition(i));
        if (touches == 0 && Raylib.IsMouseButtonDown(MouseButton.Left)) pointers.Add(Raylib.GetMousePosition());

        var joy = new Vector2(120, Raylib.GetScreenHeight() - 120);
        var buttons = Buttons();
        foreach (var p in pointers)
        {
            var d = p - joy;
            if (d.Length() < 110) { _stick = d / 70; if (_stick.Length() > 1) _stick = Vector2.Normalize(_stick); continue; }
            var hit = buttons.FirstOrDefault(b => Vector2.Distance(p, b.Pos) <= b.R);
            if (hit.Id != null) _held.Add(hit.Id);
            else if (touches == 0) _held.Add("M1");   // clic libre = ataque
        }

        if (Raylib.IsKeyDown(KeyboardKey.Z)) _held.Add("Z");
        if (Raylib.IsKeyDown(KeyboardKey.X)) _held.Add("X");
        if (Raylib.IsKeyDown(KeyboardKey.C)) _held.Add("C");
        if (Raylib.IsKeyDown(KeyboardKey.V)) _held.Add("V");
        if (Raylib.IsKeyDown(KeyboardKey.Space)) _held.Add("jump");

        foreach (var a in _held) if (!_prevHeld.Contains(a)) _pressed.Add(a);

        // Cámara: arrastrar con botón derecho, flechas y rueda
        if (Raylib.IsMouseButtonDown(MouseButton.Right))
        {
            var md = Raylib.GetMouseDelta();
            _camYaw -= md.X * 0.3f;
            _camPitch += md.Y * 0.3f;
        }
        if (Raylib.IsKeyDown(KeyboardKey.Left)) _camYaw += 120 * dt;
        if (Raylib.IsKeyDown(KeyboardKey.Right)) _camYaw -= 120 * dt;
        _camPitch = Math.Clamp(_camPitch, -5, 70);
        _camDist = Math.Clamp(_camDist - Raylib.GetMouseWheelMove(), 4, 20);
    }

    // ---------- Simulación ----------
    void Update(float dt)
    {
        foreach (var e in _entities.Values) e.Flash = MathF.Max(0, e.Flash - dt);

        foreach (var action in _pressed)
            if (action != "jump") _anim.Trigger(action);
        bool jump = _pressed.Contains("jump");
        _pressed.Clear();

        float yaw = _camYaw * Raylib.DEG2RAD;
        var fwd = new Vector3(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));
        var right = new Vector3(-fwd.Z, 0, fwd.X);
        float kx = (Raylib.IsKeyDown(KeyboardKey.D) ? 1 : 0) - (Raylib.IsKeyDown(KeyboardKey.A) ? 1 : 0) + _stick.X;
        float kz = (Raylib.IsKeyDown(KeyboardKey.W) ? 1 : 0) - (Raylib.IsKeyDown(KeyboardKey.S) ? 1 : 0) - _stick.Y;
        var move = right * kx + fwd * kz;
        if (_aiTime > 0) { _aiTime -= dt; move += _aiMove; }
        if (move.Length() > 1) move = Vector3.Normalize(move);

        bool moving = move.LengthSquared() > 0.01f;
        var ev = _anim.Update(dt, moving && _grounded);
        if (ev.Frozen) { UpdateCamera(); return; }   // hit-stop: se congela el mundo del jugador

        if (moving && !_anim.Busy) _playerYaw = MathF.Atan2(move.X, move.Z) * Raylib.RAD2DEG;
        float py = _playerYaw * Raylib.DEG2RAD;
        var facing = new Vector3(MathF.Sin(py), 0, MathF.Cos(py));

        var vel = _anim.Busy ? facing * ev.Lunge : move * 6f;
        if (jump && _grounded) { _velY = 9; _grounded = false; }
        _velY -= 25 * dt;

        MoveAxis(0, vel.X * dt);
        MoveAxis(2, vel.Z * dt);
        _grounded = false;
        MoveAxis(1, _velY * dt);
        if (_player.Y <= 0) { _player.Y = 0; _velY = 0; _grounded = true; }

        if (ev.Hit) Attack(facing);
        UpdateCamera();
    }

    BoundingBox PlayerBox() => new(
        _player - new Vector3(PlayerSize.X / 2, 0, PlayerSize.Z / 2),
        _player + new Vector3(PlayerSize.X / 2, PlayerSize.Y, PlayerSize.Z / 2));

    static bool Overlap(BoundingBox a, BoundingBox b) =>
        a.Min.X < b.Max.X && a.Max.X > b.Min.X && a.Min.Y < b.Max.Y && a.Max.Y > b.Min.Y &&
        a.Min.Z < b.Max.Z && a.Max.Z > b.Min.Z;

    void MoveAxis(int axis, float delta)
    {
        if (delta == 0) return;
        _player[axis] += delta;
        foreach (var e in _entities.Values)
        {
            var b = e.Bounds;
            if (!e.Solid || !Overlap(PlayerBox(), b)) continue;
            float half = axis == 1 ? 0 : PlayerSize[axis] / 2;
            float top = axis == 1 ? PlayerSize.Y : half;
            _player[axis] = delta > 0 ? b.Min[axis] - top : b.Max[axis] + half;
            if (axis == 1) { if (delta < 0) _grounded = true; _velY = 0; }
        }
    }

    void Attack(Vector3 facing)
    {
        var c = _player + facing * 1.2f + Vector3.UnitY;
        var box = new BoundingBox(c - new Vector3(0.9f), c + new Vector3(0.9f));
        foreach (var e in _entities.Values)
        {
            if (e.Type != "dummy" || !Overlap(box, e.Bounds)) continue;
            e.Flash = 0.15f;
            e.Pos += facing * 0.25f;
            Log.Info("Golpe a " + e.Name);
        }
    }

    void UpdateCamera()
    {
        float yaw = _camYaw * Raylib.DEG2RAD, pitch = _camPitch * Raylib.DEG2RAD;
        var target = _player + new Vector3(0, 1.5f, 0);
        var pos = target + new Vector3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch),
                                       MathF.Cos(yaw) * MathF.Cos(pitch)) * _camDist;
        pos.Y = MathF.Max(pos.Y, 0.3f);
        _camera.Target = target;
        _camera.Position = pos;
    }

    // ---------- Dibujo ----------
    void Draw()
    {
        Raylib.BeginDrawing();
        Raylib.ClearBackground(new Color(135, 190, 235, 255));
        Raylib.BeginMode3D(_camera);
        Raylib.DrawPlane(new Vector3(0, -0.01f, 0), new Vector2(60, 60), new Color(90, 140, 90, 255));
        Raylib.DrawGrid(60, 1);
        foreach (var e in _entities.Values) e.Draw();
        _anim.Draw(_player, _playerYaw);
        Raylib.EndMode3D();

        var joy = new Vector2(120, Raylib.GetScreenHeight() - 120);
        Raylib.DrawCircleV(joy, 70, new Color(0, 0, 0, 60));
        Raylib.DrawCircleV(joy + _stick * 50, 28, new Color(255, 255, 255, 160));
        foreach (var b in Buttons())
        {
            Raylib.DrawCircleV(b.Pos, b.R, new Color(0, 0, 0, _held.Contains(b.Id) ? 170 : 80));
            string label = b.Id == "jump" ? "SALTO" : b.Id;
            Raylib.DrawText(label, (int)b.Pos.X - Raylib.MeasureText(label, 20) / 2, (int)b.Pos.Y - 10, 20, Color.White);
        }
        Raylib.DrawFPS(10, 10);
        Raylib.DrawText("WASD mover | ESPACIO salto | clic M1 | Z X C V | boton derecho: camara", 10, 35, 18, Color.DarkGray);

        if (_shots.Count > 0) CaptureShots();
        Raylib.EndDrawing();
    }

    void CaptureShots()
    {
        Rlgl.DrawRenderBatchActive();
        var img = Raylib.LoadImageFromScreen();
        foreach (var (path, reply) in _shots)
        {
            if (Raylib.ExportImage(img, path)) reply.TrySetResult(new { path });
            else reply.TrySetException(new IOException("No se pudo guardar " + path));
        }
        Raylib.UnloadImage(img);
        _shots.Clear();
    }

    // ---------- API ----------
    void ProcessCommands()
    {
        for (int i = 0; i < 8 && _server.Queue.TryDequeue(out var r); i++)
        {
            try
            {
                if (r.Body.Str("cmd") == "take_screenshot")
                {
                    string name = SafeName(r.Body.Str("name", $"shot_{DateTime.Now:yyyyMMdd_HHmmss_fff}"));
                    _shots.Add((Path.Combine(_assets, name + ".png"), r.Reply));
                }
                else r.Reply.TrySetResult(Execute(r.Body));
            }
            catch (Exception ex) { r.Reply.TrySetException(ex); }
        }
    }

    object Execute(JsonElement c)
    {
        switch (c.Str("cmd"))
        {
            case "help":
                return new
                {
                    commands = new[] { "spawn_entity", "load_glb", "remove_entity", "take_screenshot", "create_mesh",
                        "input", "play_anim", "define_move", "get_state", "get_logs" }
                };
            case "get_logs":
                return Log.Since((long)c.Num("since"), c.Has("level", out _) ? c.Str("level") : null);
            case "get_state":
                return new
                {
                    fps = Raylib.GetFPS(),
                    player = V(_player),
                    yaw = _playerYaw,
                    anim = _anim.Current,
                    entities = _entities.Values.Select(e => new { name = e.Name, type = e.Type, pos = V(e.Pos) })
                };
            case "spawn_entity":
            {
                string type = c.Str("type", "box");
                if (type is not ("box" or "dummy")) throw new ArgumentException("type debe ser box o dummy");
                var size = c.Vec("size", type == "dummy" ? new(0.9f, 2, 0.9f) : Vector3.One);
                return Add(new Entity
                {
                    Name = NewName(c, type), Type = type, Size = size, Solid = c.Flag("solid", true),
                    Pos = c.Vec("pos", new(0, size.Y / 2, 3)), Color = c.Hex("color", Color.Gray)
                });
            }
            case "load_glb":
            {
                string path = AssetPath(c.Str("path"));
                var root = ModelRoot.Load(path);      // SharpGLTF valida el archivo antes de Raylib
                var model = Raylib.LoadModel(path);
                if (model.MeshCount == 0) throw new InvalidDataException("Modelo sin mallas");
                Log.Info($"GLB cargado: {Path.GetFileName(path)} ({root.LogicalMeshes.Count} mallas)");
                return Add(new Entity
                {
                    Name = NewName(c, "model"), Type = "model", Model = model,
                    Local = Raylib.GetModelBoundingBox(model), Scale = c.Num("scale", 1),
                    Pos = c.Vec("pos", new(0, 0, 3)), Solid = c.Flag("solid", true)
                });
            }
            case "create_mesh":
            {
                if (!c.Has("spec", out var spec)) throw new ArgumentException("Falta spec");
                var mesh = OneScriptMesh.Build(spec);
                string name = SafeName(spec.Str("name", "mesh"));
                string glb = Path.Combine(_assets, name + ".glb"), png = Path.Combine(_assets, name + ".png");
                mesh.ExportGlb(glb);
                mesh.RenderViews(png);
                if (c.Flag("spawn", true))
                {
                    var model = mesh.ToModel();
                    if (_entities.Remove(name, out var old)) old.Unload();
                    Add(new Entity
                    {
                        Name = name, Type = "mesh", Model = model, Outline = mesh.ToOutline(),
                        Local = Raylib.GetModelBoundingBox(model),
                        Pos = c.Vec("pos", new(-4, 1, 4)), Solid = c.Flag("solid", true)
                    });
                }
                return new { glb, png, triangles = mesh.TriangleCount };
            }
            case "remove_entity":
            {
                if (!_entities.Remove(c.Str("name"), out var e)) throw new KeyNotFoundException("Entidad no encontrada");
                e.Unload();
                return new { removed = e.Name };
            }
            case "input":
            {
                if (c.Has("move", out var m))
                {
                    _aiMove = new Vector3(m[0].GetSingle(), 0, m[1].GetSingle());   // [x, z] en mundo
                    _aiTime = Math.Clamp(c.Num("seconds", 0.5f), 0, 10);
                }
                if (c.Has("press", out var press))
                    foreach (var p in press.EnumerateArray())
                        _pressed.Add(Actions.FirstOrDefault(a => a.Equals(p.GetString(), StringComparison.OrdinalIgnoreCase))
                                     ?? throw new ArgumentException("Accion desconocida"));
                return new { accepted = true };
            }
            case "define_move":
                return new { defined = _anim.Define(c) };
            case "play_anim":
                if (c.Has("steps", out _)) _anim.Play(_anim.Define(c));
                else _anim.Play(c.Str("name"));
                return new { playing = _anim.Current };
            default:
                throw new ArgumentException("cmd desconocido: " + c.Str("cmd"));
        }
    }

    static float[] V(Vector3 v) => new[] { v.X, v.Y, v.Z };

    object Add(Entity e)
    {
        if (_entities.Count >= MaxEntities || _entities.ContainsKey(e.Name))
        {
            e.Unload();
            throw new InvalidOperationException("Nombre repetido o limite de entidades: " + e.Name);
        }
        _entities.Add(e.Name, e);
        return new { name = e.Name, pos = V(e.Pos) };
    }

    string NewName(JsonElement c, string prefix) => c.Str("name", $"{prefix}_{Guid.NewGuid().ToString("N")[..6]}");

    static string SafeName(string s)
    {
        string clean = new(s.Where(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-').Take(64).ToArray());
        return clean.Length > 0 ? clean : throw new ArgumentException("Nombre no valido");
    }

    string AssetPath(string p)
    {
        if (p.StartsWith("../Assets/")) p = p["../Assets/".Length..];
        string full = Path.GetFullPath(Path.Combine(_assets, p));
        if (!full.StartsWith(_assets + Path.DirectorySeparatorChar) || !full.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Solo se admiten .glb dentro de Assets");
        return File.Exists(full) ? full : throw new FileNotFoundException("No existe " + p);
    }

    public void Dispose()
    {
        _server.Dispose();
        foreach (var e in _entities.Values) e.Unload();
        Raylib.CloseWindow();
    }
}
