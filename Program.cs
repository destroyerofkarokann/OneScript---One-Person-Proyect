using OneScript.Api;
using OneScript.Core;
using OneScript.Editor;
using OneScript.Scripting;

string project = "Project";
int port = 5050;
bool runtime = false;
bool mobile = false;
string? scene = null;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--project" when i + 1 < args.Length: project = args[++i]; break;
        case "--port" when i + 1 < args.Length && int.TryParse(args[i + 1], out int p): port = p; i++; break;
        case "--scene" when i + 1 < args.Length: scene = args[++i]; break;
        case "--runtime": runtime = true; break;
        case "--mobile": mobile = true; break;
    }
}

AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Excepcion no controlada: " + e.ExceptionObject);
TaskScheduler.UnobservedTaskException += (_, e) =>
{
    Log.Exception("Tarea en segundo plano", e.Exception);
    e.SetObserved();
};

try
{
    using var engine = new Engine(new EngineOptions { ProjectRoot = Path.GetFullPath(project), RunWhenMinimized = !runtime });
    if (mobile) engine.Input.Platform = PlatformMode.Mobile;
    var scripts = new ScriptHost { AutoReload = !runtime };
    engine.AddLayer(scripts);

    if (runtime)
    {
        if (scene != null) engine.Scene.LoadFile(engine.Paths.Resolve(scene, ".scene.json"));
        engine.SetSimulating(true);
        engine.Run();
        return 0;
    }

    var editor = new EditorUI(scripts);
    engine.AddLayer(editor);
    if (scene != null)
    {
        try { editor.LoadScene(scene); }
        catch (Exception ex) { Log.Exception("Escena inicial", ex); }
    }
    using var api = new LocalHttpServer(port, e => new ApiRouter(e, editor, scripts));
    engine.AddLayer(api);
    engine.Run();
    return 0;
}
catch (Exception ex)
{
    Log.Error("Fallo fatal: " + ex);
    return 1;
}
