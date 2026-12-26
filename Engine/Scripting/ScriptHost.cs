using System.Diagnostics;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Scripting;

public sealed record ScriptDiagnostic(string File, int Line, int Column, string Severity, string Code, string Message)
{
    internal string Path = "";
}

public sealed class ScriptCompileResult
{
    public bool Ok;
    public bool Skipped;
    public double Milliseconds;
    public string[] Types = Array.Empty<string>();
    public string[] Files = Array.Empty<string>();
    public ScriptDiagnostic[] Diagnostics = Array.Empty<ScriptDiagnostic>();
    public int Migrated;
    public string[] Dropped = Array.Empty<string>();
}

public sealed class ScriptHost : IEngineLayer, IDisposable
{
    const string GlobalUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.Linq;
        global using System.Numerics;
        global using OneScript.Core;
        global using OneScript.Anim;
        global using OneScript.Audio;
        global using OneScript.Gameplay;
        global using OneScript.Graphics;
        global using OneScript.Modeling;
        global using OneScript.Navigation;
        global using OneScript.Particles;
        global using OneScript.Physics;
        global using OneScript.Procedural;
        global using OneScript.UI;
        global using OneScript.World;
        global using Raylib_cs;
        global using Color = Raylib_cs.Color;
        """;

    Engine _engine = null!;
    FileSystemWatcher? _watcher;
    volatile bool _changed;
    float _debounce;
    int _generation;
    AssemblyLoadContext? _context;
    readonly Dictionary<string, Type> _types = new(StringComparer.OrdinalIgnoreCase);
    readonly List<WeakReference> _unloading = new();
    MetadataReference[]? _references;

    public ScriptCompileResult Last { get; private set; } = new() { Ok = true, Skipped = true };
    public IReadOnlyDictionary<string, Type> Types => _types;
    public bool AutoReload = true;

    public string Folder => _engine.Paths.Scripts;

    public void OnAttach(Engine engine)
    {
        _engine = engine;
        Directory.CreateDirectory(Folder);
        Log.ScriptRoot = Folder;
        Compile();
        try
        {
            _watcher = new FileSystemWatcher(Folder, "*.cs") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            _watcher.Changed += (_, _) => _changed = true;
            _watcher.Created += (_, _) => _changed = true;
            _watcher.Deleted += (_, _) => _changed = true;
            _watcher.Renamed += (_, _) => _changed = true;
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.Warn($"Sin recarga automatica de scripts: {ex.Message}"); }
    }

    public void OnFrameBegin(float dt)
    {
        if (!AutoReload) return;
        if (_changed)
        {
            _changed = false;
            _debounce = 0.3f;
        }
        if (_debounce > 0 && (_debounce -= dt) <= 0) Compile();
    }

    public string PathFor(string name)
    {
        string clean = ProjectPaths.SafeName(name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? name[..^3] : name);
        return Path.Combine(Folder, clean + ".cs");
    }

    public static string Template(string className) => $$"""
        public class {{className}} : ScriptBehaviour
        {
            public float Speed = 4f;

            public override void Start()
            {
            }

            public override void Update(float dt)
            {
            }
        }

        """;

    public ScriptCompileResult Write(string name, string? code)
    {
        string path = PathFor(name);
        string className = Path.GetFileNameWithoutExtension(path);
        if (!SyntaxFacts.IsValidIdentifier(className)) throw new ArgumentException($"'{className}' no es un nombre de clase C# valido");
        SceneManager.WriteAtomic(path, string.IsNullOrWhiteSpace(code) ? Template(className) : code);
        var result = Compile();
        _changed = false;
        _debounce = 0;
        return result;
    }

    public ScriptCompileResult Recompile()
    {
        var result = Compile();
        _changed = false;
        _debounce = 0;
        return result;
    }

    public bool Delete(string name)

    {
        string path = PathFor(name);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        Compile();
        _changed = false;
        _debounce = 0;
        return true;
    }

    MetadataReference[] References()
    {
        if (_references != null) return _references;
        var list = new List<MetadataReference>();
        var tpa = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var file in tpa)
        {
            string n = Path.GetFileNameWithoutExtension(file);
            if (n.StartsWith("System.", StringComparison.Ordinal) || n is "System" or "mscorlib" or "netstandard" || n == "Microsoft.CSharp")
                list.Add(MetadataReference.CreateFromFile(file));
        }
        list.Add(MetadataReference.CreateFromFile(typeof(Engine).Assembly.Location));
        list.Add(MetadataReference.CreateFromFile(typeof(Raylib).Assembly.Location));
        return _references = list.ToArray();
    }

    public ScriptCompileResult Compile()
    {
        var sw = Stopwatch.StartNew();
        var result = new ScriptCompileResult();
        var files = Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.cs", SearchOption.AllDirectories) : Array.Empty<string>();
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        result.Files = files.Select(f => _engine.Paths.Relative(f)).ToArray();

        Type[] newTypes = Array.Empty<Type>();
        AssemblyLoadContext? context = null;
        if (files.Length > 0)
        {
            var parse = new CSharpParseOptions(LanguageVersion.Latest);
            var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText(GlobalUsings, parse, "GlobalUsings.g.cs", Encoding.UTF8) };
            foreach (var f in files)
            {
                string text;
                try { text = File.ReadAllText(f); }
                catch (IOException)
                {
                    Thread.Sleep(50);
                    text = File.ReadAllText(f);
                }
                trees.Add(CSharpSyntaxTree.ParseText(text, parse, f, Encoding.UTF8));
            }

            var compilation = CSharpCompilation.Create(
                $"OneScript.Scripts.{++_generation}",
                trees,
                References(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, nullableContextOptions: NullableContextOptions.Disable));

            using var pe = new MemoryStream();
            using var pdb = new MemoryStream();
            var emit = compilation.Emit(pe, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
            result.Diagnostics = emit.Diagnostics
                .Where(d => d.Severity >= DiagnosticSeverity.Warning)
                .Select(ToDiagnostic)
                .OrderByDescending(d => d.Severity == "error")
                .Take(50)
                .ToArray();

            if (!emit.Success)
            {
                result.Ok = false;
                result.Milliseconds = sw.Elapsed.TotalMilliseconds;
                result.Types = _types.Keys.ToArray();
                foreach (var d in result.Diagnostics.Where(d => d.Severity == "error").Take(8))
                    Log.Error($"{d.File}({d.Line},{d.Column}) {d.Code}: {d.Message}", d.Path, d.Line);
                Log.Warn("Los scripts no compilan: se mantiene la version anterior");
                return Last = result;
            }

            pe.Position = 0;
            pdb.Position = 0;
            context = new AssemblyLoadContext($"scripts-{_generation}", isCollectible: true);
            var asm = context.LoadFromStream(pe, pdb);
            newTypes = asm.GetTypes()
                .Where(t => t.IsClass && !t.IsAbstract && typeof(ScriptBehaviour).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null)
                .ToArray();

            var clash = newTypes.FirstOrDefault(t => ComponentFactory.IsBuiltin(t.Name));
            var dup = newTypes.GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
            if (clash != null || dup != null)
            {
                context.Unload();
                result.Ok = false;
                string msg = clash != null ? $"El script '{clash.Name}' usa el nombre de un componente del motor" : $"Hay dos scripts llamados '{dup!.Key}'";
                result.Diagnostics = result.Diagnostics.Prepend(new ScriptDiagnostic("", 0, 0, "error", "OS0001", msg)).ToArray();
                result.Types = _types.Keys.ToArray();
                Log.Error(msg);
                return Last = result;
            }
        }

        Swap(newTypes, result);
        var old = _context;
        _context = context;
        if (old != null)
        {
            _unloading.Add(new WeakReference(old));
            old.Unload();
        }
        _unloading.RemoveAll(w => !w.IsAlive);

        result.Ok = true;
        result.Types = _types.Keys.OrderBy(k => k).ToArray();
        result.Milliseconds = sw.Elapsed.TotalMilliseconds;
        Log.Info($"Scripts compilados: {result.Types.Length} tipos en {result.Milliseconds:0} ms" + (result.Migrated > 0 ? $", {result.Migrated} instancias recargadas" : ""));
        return Last = result;
    }

    static ScriptDiagnostic ToDiagnostic(Diagnostic d)
    {
        var span = d.Location.GetLineSpan();
        return new ScriptDiagnostic(
            Path.GetFileName(span.Path ?? ""),
            span.StartLinePosition.Line + 1,
            span.StartLinePosition.Character + 1,
            d.Severity.ToString().ToLowerInvariant(),
            d.Id,
            d.GetMessage()) { Path = span.Path ?? "" };
    }

    void Swap(Type[] newTypes, ScriptCompileResult result)
    {
        foreach (var name in _types.Keys) ComponentFactory.Unregister(name);
        _types.Clear();
        foreach (var t in newTypes)
        {
            var type = t;
            _types[type.Name] = type;
            ComponentFactory.Register(type.Name, () => (Component)Activator.CreateInstance(type)!);
        }

        var dropped = new List<string>();
        var scene = _engine.Scene;
        var entities = scene.Entities.ToArray();
        foreach (var e in entities)
        {
            if (e.IsDestroyed) continue;
            var olds = e.Components.OfType<ScriptBehaviour>().Where(c => c.GetType().Assembly != (_types.TryGetValue(c.TypeName, out var nt) ? nt.Assembly : null)).ToArray();
            foreach (var oldComp in olds)
            {
                string data = JsonUtil.Write(w =>
                {
                    w.WriteStartObject();
                    w.WriteBoolean("enabled", oldComp.Enabled);
                    oldComp.Write(w);
                    w.WriteEndObject();
                });
                bool started = oldComp.Started;
                string typeName = oldComp.TypeName;
                e.RemoveComponent(oldComp);
                if (!_types.ContainsKey(typeName))
                {
                    using var kept = JsonDocument.Parse(data);
                    var missing = new MissingComponent(typeName);
                    missing.Read(kept.RootElement);
                    e.AddComponent(missing);
                    dropped.Add($"{e.Name}.{typeName}");
                    continue;
                }
                try
                {
                    using var doc = JsonDocument.Parse(data);
                    var fresh = ComponentFactory.Create(typeName);
                    fresh.Read(doc.RootElement);
                    e.AddComponent(fresh);
                    fresh.Started = started && _engine.Simulating;
                    result.Migrated++;
                }
                catch (Exception ex)
                {
                    dropped.Add($"{e.Name}.{typeName}");
                    Log.Exception($"Recarga de {e.Name}.{typeName}", ex);
                }
            }
        }
        result.Migrated += scene.ResolveMissing();
        result.Dropped = dropped.ToArray();
        foreach (var d in dropped) Log.Warn($"La clase ya no existe; se conservan sus datos: {d}");
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    public void OnShutdown() => Dispose();
}
