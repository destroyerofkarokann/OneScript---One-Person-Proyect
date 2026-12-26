using System.Numerics;
using OneScript.Anim;
using OneScript.Audio;
using OneScript.Graphics;
using OneScript.Navigation;
using OneScript.Particles;
using OneScript.Physics;
using OneScript.UI;
using OneScript.World;
using Raylib_cs;

namespace OneScript.Core;

public interface IEngineLayer
{
    void OnAttach(Engine engine) { }
    void OnFrameBegin(float dt) { }
    void OnDrawScreen() { }
    void OnPostDraw() { }
    void OnShutdown() { }
}

public sealed class EngineOptions
{
    public string ProjectRoot = "Project";
    public string Title = "OneScript Engine";
    public int Width = 1280;
    public int Height = 720;
    public int TargetFps = 60;
    public bool Msaa = true;
    public bool Resizable = true;
    public bool RunWhenMinimized;
}

public sealed class Engine : IDisposable
{
    public const float FixedDt = 1f / 60f;
    const int MaxFixedSteps = 5;

    readonly List<IEngineLayer> _layers = new();
    float _accumulator;
    float _frameMsSmoothed;
    bool _disposed;

    public Engine(EngineOptions options)
    {
        Options = options;
        Paths = new ProjectPaths(options.ProjectRoot).EnsureCreated();

        Raylib.SetTraceLogLevel(TraceLogLevel.Warning);
        var flags = (ConfigFlags)0;
        if (options.Msaa) flags |= ConfigFlags.Msaa4xHint;
        if (options.Resizable) flags |= ConfigFlags.ResizableWindow;
        if (options.RunWhenMinimized) flags |= ConfigFlags.AlwaysRunWindow;
        Raylib.SetConfigFlags(flags);
        Raylib.InitWindow(options.Width, options.Height, options.Title);
        if (!Raylib.IsWindowReady()) throw new InvalidOperationException("No se pudo crear la ventana OpenGL");
        Raylib.SetTargetFPS(options.TargetFps);

        Environment = new EnvironmentSystem();
        Shaders = new ShaderLibrary();
        Shaders.Init();
        Assets = new AssetCache(Paths);
        if (Shaders.IsValid(Shading.Lit)) Assets.DefaultShader = Shaders.Get(Shading.Lit);
        Scene = new SceneManager(Assets, Environment) { Engine = this };
        Anims = new AnimLibrary(Paths);
        Events = new EventBus();
        Scheduler = new Scheduler();
        Saves = new SaveSystem(Paths.Saves);
        Input = new InputSystem();
        Cameras = new CameraRig { Raycaster = new SceneQuery(Scene) };
        Renderer = new RenderPipeline(Shaders, Assets);
        Terrain = new ChunkStreamer(Shaders, Renderer);
        Physics = new PhysicsWorld(Scene, Events) { Ground = Terrain };
        Instancing = new InstancedBatcher(Shaders, Renderer, Terrain);
        Nav = new NavGrid(Scene, Terrain, Renderer);
        Particles = new ParticleSystem(Events, Renderer);
        Audio = new AudioEngine(Assets, Paths, Events);
        Canvas = new RuntimeCanvas(Assets, Events, Input);
        Renderer.AddHook(RenderStage.RuntimeUI, Canvas.Draw);
        Renderer.AddHook(RenderStage.RuntimeUI, _ => Input.DrawTouchControls());

        PlayMode = new PlayModeManager(this);

        Scene.EntityDestroyed += e =>
        {
            Events.RemoveOwner(e);
            Scheduler.CancelOwner(e);
        };
        Scene.Cleared += () =>
        {
            Physics.Reset();
            Particles.Clear();
            Audio.StopAll();
        };

        Log.Info($"OneScript Engine listo. Proyecto: {Paths.Root}");
    }

    public EngineOptions Options { get; }
    public ProjectPaths Paths { get; }
    public SceneManager Scene { get; }
    public AssetCache Assets { get; }
    public EventBus Events { get; }
    public Scheduler Scheduler { get; }
    public SaveSystem Saves { get; }
    public InputSystem Input { get; }
    public CameraRig Cameras { get; }
    public EnvironmentSystem Environment { get; }
    public ShaderLibrary Shaders { get; }
    public RenderPipeline Renderer { get; }
    public AnimLibrary Anims { get; }
    public PhysicsWorld Physics { get; }
    public ChunkStreamer Terrain { get; }
    public InstancedBatcher Instancing { get; }
    public NavGrid Nav { get; }
    public ParticleSystem Particles { get; }
    public AudioEngine Audio { get; }
    public RuntimeCanvas Canvas { get; }
    public PlayModeManager PlayMode { get; }

    float _hitStop;
    public float HitStopRemaining => _hitStop;

    public void HitStop(float seconds) => _hitStop = MathF.Max(_hitStop, Math.Clamp(seconds, 0f, 1f));

    internal void ClearHitStop() => _hitStop = 0;

    public MainThreadDispatcher Dispatcher { get; } = new();

    public bool Simulating { get; private set; }
    public bool Paused { get; private set; }
    public string PlayState => !Simulating ? "Edit" : Paused ? "Pause" : "Play";
    int _stepFrames;
    public float TimeScale = 1f;
    public double Time { get; private set; }
    public long FrameCount { get; private set; }
    public int Fps { get; private set; }
    public float FrameTimeMs => _frameMsSmoothed;

    public Func<Camera3D?>? CameraProvider;
    public RenderTexture2D? ViewportTarget;
    public Rectangle? ViewportRect;
    public Camera3D CurrentCamera { get; private set; }

    public int ViewWidth => ViewportTarget is { } rt ? rt.Texture.Width : Raylib.GetScreenWidth();
    public int ViewHeight => ViewportTarget is { } rt ? rt.Texture.Height : Raylib.GetScreenHeight();

    public void AddLayer(IEngineLayer layer)
    {
        _layers.Add(layer);
        layer.OnAttach(this);
    }

    public void SetSimulating(bool on)
    {
        if (on == Simulating) return;
        Simulating = on;
        Paused = false;
        _stepFrames = 0;
        _accumulator = 0;
        Physics.Reset();
        if (on) Scene.ResetStarted();
        else
        {
            Audio.StopAll();
            Input.CursorLocked = false;
        }
        Log.Info(on ? "Simulacion iniciada" : "Simulacion detenida");
    }

    public void SetPaused(bool paused)
    {
        if (!Simulating) throw new InvalidOperationException("Solo se puede pausar durante Play");
        if (paused == Paused) return;
        Paused = paused;
        _stepFrames = 0;
        _accumulator = 0;
        if (paused) Input.CursorLocked = false;
        Log.Info(paused ? "Simulacion en pausa" : "Simulacion reanudada");
    }

    public void StepFrames(int frames)
    {
        if (!Simulating || !Paused) throw new InvalidOperationException("step requiere Play en pausa");
        _stepFrames += Math.Clamp(frames, 1, 600);
    }

    public void Run()
    {
        while (!Raylib.WindowShouldClose()) Frame();
    }

    public void Frame()
    {
        float raw = Raylib.GetFrameTime();
        float dt = MathF.Min(raw, 0.1f);
        _frameMsSmoothed = _frameMsSmoothed <= 0 ? raw * 1000f : _frameMsSmoothed + (raw * 1000f - _frameMsSmoothed) * 0.1f;
        Fps = Raylib.GetFPS();
        FrameCount++;

        var rect = ViewportRect ?? new Rectangle(0, 0, Raylib.GetScreenWidth(), Raylib.GetScreenHeight());
        Input.Update(rect, new Vector2(ViewWidth, ViewHeight));
        Dispatcher.Pump();

        for (int i = 0; i < _layers.Count; i++)
        {
            try { _layers[i].OnFrameBegin(dt); }
            catch (Exception ex) { Log.Exception($"{_layers[i].GetType().Name}.OnFrameBegin", ex); }
        }

        float simDt = dt;
        if (_hitStop > 0)
        {
            _hitStop = MathF.Max(0, _hitStop - dt);
            simDt = 0;
        }

        Canvas.Update(new Vector2(ViewWidth, ViewHeight));

        if (Simulating && Paused)
        {
            if (_stepFrames > 0)
            {
                _stepFrames--;
                simDt = FixedDt;
            }
            else simDt = 0;
        }

        if (!Simulating) Scene.UpdateEditMode(simDt);
        else if (simDt > 0)
        {
            float scaled = Paused ? FixedDt : simDt * TimeScale;
            Time += scaled;
            _accumulator += scaled;
            int steps = 0;
            while (_accumulator >= FixedDt && steps < MaxFixedSteps)
            {
                Scene.UpdateTransforms();
                Scene.FixedUpdate(FixedDt);
                Scene.UpdateTransforms();
                Physics.Step(FixedDt);
                _accumulator -= FixedDt;
                steps++;
            }
            if (steps == MaxFixedSteps) _accumulator = 0;
            Scheduler.Update(scaled);
            Scene.Update(scaled);
        }
        Particles.Update(simDt * TimeScale);

        Scene.UpdateTransforms();
        Cameras.Update(Scene, dt);
        CurrentCamera = CameraProvider?.Invoke() ?? Cameras.Camera;
        Terrain.Update(CurrentCamera.Position, dt);
        Audio.Update(CurrentCamera, dt);

        if (ViewportTarget is { } target)
        {
            Renderer.Render(Scene, Environment, CurrentCamera, target, target.Texture.Width, target.Texture.Height, dt, (float)Raylib.GetTime());
            Raylib.BeginDrawing();
            Raylib.ClearBackground(new Color(18, 19, 23, 255));
        }
        else
        {
            Raylib.BeginDrawing();
            Renderer.Render(Scene, Environment, CurrentCamera, null, Raylib.GetScreenWidth(), Raylib.GetScreenHeight(), dt, (float)Raylib.GetTime());
        }

        for (int i = 0; i < _layers.Count; i++)
        {
            try { _layers[i].OnDrawScreen(); }
            catch (Exception ex) { Log.Exception($"{_layers[i].GetType().Name}.OnDrawScreen", ex); }
        }
        for (int i = 0; i < _layers.Count; i++)
        {
            try { _layers[i].OnPostDraw(); }
            catch (Exception ex) { Log.Exception($"{_layers[i].GetType().Name}.OnPostDraw", ex); }
        }
        Raylib.EndDrawing();

        Scene.FlushDestroyed();
        Assets.Collect();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        for (int i = _layers.Count - 1; i >= 0; i--)
        {
            try { _layers[i].OnShutdown(); }
            catch (Exception ex) { Log.Exception($"{_layers[i].GetType().Name}.OnShutdown", ex); }
        }
        Dispatcher.CancelAll(new ObjectDisposedException(nameof(Engine), "Motor cerrandose"));
        Scene.Clear();
        Canvas.Clear();
        Audio.Dispose();
        Terrain.UnloadAll();
        Instancing.Dispose();
        Particles.Dispose();
        Assets.Dispose();
        Audio.CloseDevice();
        Renderer.Dispose();
        Shaders.Dispose();
        Raylib.CloseWindow();
    }
}
