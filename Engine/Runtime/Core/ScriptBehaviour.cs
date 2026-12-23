using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using OneScript.Audio;
using OneScript.Navigation;
using OneScript.Particles;
using OneScript.Physics;
using OneScript.UI;
using Raylib_cs;

namespace OneScript.Core;

public abstract class ScriptBehaviour : Component, ICollisionListener
{
    static readonly ConditionalWeakTable<Type, FieldInfo[]> FieldCache = new();

    public override string TypeName => GetType().Name;

    protected Engine Engine => Entity.Scene.Engine ?? throw new InvalidOperationException("El script no esta en una escena con motor");
    protected SceneManager Scene => Entity.Scene;
    protected InputSystem Input => Engine.Input;
    protected PhysicsWorld Physics => Engine.Physics;
    protected AudioEngine Audio => Engine.Audio;
    protected ParticleSystem Particles => Engine.Particles;
    protected RuntimeCanvas Ui => Engine.Canvas;
    protected NavGrid Nav => Engine.Nav;
    protected EventBus Events => Engine.Events;
    protected Scheduler Scheduler => Engine.Scheduler;
    protected CameraRig Cameras => Engine.Cameras;
    protected SaveSystem Saves => Engine.Saves;
    protected float Time => (float)Engine.Time;
    protected Vector3 Position
    {
        get => Entity.Position;
        set => Entity.Position = value;
    }

    public virtual void Start() { }
    public virtual void Update(float dt) { }
    public virtual void FixedUpdate(float dt) { }
    public virtual void OnDestroy() { }
    public virtual void OnCollisionEnter(Entity other, Vector3 normal) { }
    public virtual void OnTriggerEnter(Entity other) { }
    public virtual void OnTriggerExit(Entity other) { }

    protected internal sealed override void OnStart() => Start();
    protected internal sealed override void OnUpdate(float dt) => Update(dt);
    protected internal sealed override void OnFixedUpdate(float fixedDt) => FixedUpdate(fixedDt);
    protected internal sealed override void OnDetach() => OnDestroy();

    protected T? GetComponent<T>() where T : Component => Entity.GetComponent<T>();
    protected Entity? Find(string name) => Scene.Find(name);
    protected void Destroy(Entity e) => Scene.Destroy(e);
    protected void Print(string message) => Log.Info($"[{TypeName}] {message}");
    protected Entity Spawn(string prefab, Vector3 position, string? name = null) =>
        Scene.InstantiateFile(Engine.Paths.Resolve(prefab, ".prefab.json"), null, position, name);
    protected int On(string eventName, Action<object?> handler) => Events.Subscribe(eventName, handler, Entity);
    protected void Emit(string eventName, object? payload = null) => Events.Emit(eventName, payload);
    protected void After(float seconds, Action action) => Scheduler.After(seconds, action, Entity);

    static FieldInfo[] Fields(Type t) => FieldCache.GetValue(t, type => type
        .GetFields(BindingFlags.Public | BindingFlags.Instance)
        .Where(f => !f.IsInitOnly && f.DeclaringType != typeof(Component) && f.DeclaringType != typeof(ScriptBehaviour) && Supported(f.FieldType))
        .ToArray());

    static bool Supported(Type t) =>
        t == typeof(float) || t == typeof(int) || t == typeof(bool) || t == typeof(string) || t == typeof(double) ||
        t == typeof(Vector2) || t == typeof(Vector3) || t == typeof(Color) || t.IsEnum;

    public IEnumerable<(string Name, object? Value)> FieldValues() => Fields(GetType()).Select(f => (f.Name, f.GetValue(this)));

    public override void Write(Utf8JsonWriter w)
    {
        foreach (var f in Fields(GetType()))
        {
            var v = f.GetValue(this);
            switch (v)
            {
                case float x: w.WriteNumber(f.Name, x); break;
                case double x: w.WriteNumber(f.Name, x); break;
                case int x: w.WriteNumber(f.Name, x); break;
                case bool x: w.WriteBoolean(f.Name, x); break;
                case string x: w.WriteString(f.Name, x); break;
                case Vector2 x: w.WriteVec2(f.Name, x); break;
                case Vector3 x: w.WriteVec3(f.Name, x); break;
                case Color x: w.WriteColor(f.Name, x); break;
                case Enum x: w.WriteString(f.Name, x.ToString()); break;
            }
        }
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        Enabled = d.Flag("enabled", Enabled);
        foreach (var f in Fields(GetType()))
        {
            if (!d.Has(f.Name)) continue;
            var t = f.FieldType;
            object value =
                t == typeof(float) ? d.Num(f.Name) :
                t == typeof(double) ? (double)d.Num(f.Name) :
                t == typeof(int) ? d.Int(f.Name) :
                t == typeof(bool) ? d.Flag(f.Name) :
                t == typeof(string) ? d.Str(f.Name) :
                t == typeof(Vector2) ? d.Vec2(f.Name, default) :
                t == typeof(Vector3) ? d.Vec3(f.Name, default) :
                t == typeof(Color) ? d.Col(f.Name, Color.White) :
                Enum.TryParse(t, d.Str(f.Name), true, out var e) ? e! : throw JsonUtil.Bad(f.Name, string.Join(", ", Enum.GetNames(t)));
            f.SetValue(this, value);
        }
    }
}
