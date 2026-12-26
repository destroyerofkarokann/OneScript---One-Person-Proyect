using System.Text.Json;
using OneScript.Anim;
using OneScript.Graphics;

namespace OneScript.Core;

public interface IAfterApply
{
    void AfterApply();
}

public abstract class Component
{
    public Entity Entity { get; internal set; } = null!;
    public bool Enabled = true;
    internal bool Started;

    public abstract string TypeName { get; }

    protected internal virtual bool RunInEditMode => false;

    protected internal virtual void OnAttach() { }
    protected internal virtual void OnDetach() { }
    protected internal virtual void OnStart() { }
    protected internal virtual void OnUpdate(float dt) { }
    protected internal virtual void OnFixedUpdate(float fixedDt) { }

    public abstract void Write(Utf8JsonWriter w);
    public abstract void Read(JsonElement data);
}

public sealed class MissingComponent : Component
{
    readonly string _type;
    readonly Dictionary<string, JsonElement> _data = new();

    public MissingComponent(string type) => _type = type;

    public override string TypeName => _type;

    public override void Write(Utf8JsonWriter w)
    {
        foreach (var (key, value) in _data)
        {
            w.WritePropertyName(key);
            value.WriteTo(w);
        }
    }

    public override void Read(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return;
        Enabled = data.Flag("enabled", Enabled);
        foreach (var p in data.EnumerateObject())
            if (p.Name is not ("type" or "enabled")) _data[p.Name] = p.Value.Clone();
    }
}

public static class ComponentFactory
{
    static readonly Dictionary<string, Func<Component>> Factories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MeshRenderer"] = () => new MeshRenderer(),
        ["Collider"] = () => new Collider(),
        ["Camera"] = () => new CameraComponent(),
        ["Rig"] = () => new UniversalRig(),
        ["RigBone"] = () => new RigBone(),
        ["Animator"] = () => new AnimPlayer(),
        ["Rig18"] = () => new OneScript.Modeling.UniversalRig18(),
        ["AnimatorRig18"] = () => new OneScript.Gameplay.AnimatorRig18(),
        ["Rigidbody"] = () => new OneScript.Physics.Rigidbody(),
        ["NavAgent"] = () => new OneScript.Navigation.NavAgent(),
        ["ParticleEmitter"] = () => new OneScript.Particles.ParticleEmitter(),
        ["AudioSource"] = () => new OneScript.Audio.AudioSource(),
        ["Terrain"] = () => new OneScript.World.TerrainComponent(),
        ["Scatter"] = () => new OneScript.World.ScatterComponent(),
        ["CharacterMotor"] = () => new OneScript.Gameplay.CharacterMotor(),
        ["Light"] = () => new LightComponent(),
        ["BoxCollider"] = () => new Collider { Shape = ColliderShape.Box },
        ["SphereCollider"] = () => new Collider { Shape = ColliderShape.Sphere },
        ["CapsuleCollider"] = () => new Collider { Shape = ColliderShape.Capsule },
    };

    static readonly HashSet<string> Builtin = new(Factories.Keys, StringComparer.OrdinalIgnoreCase);

    public static bool IsBuiltin(string type) => Builtin.Contains(type);

    public static bool Has(string type) => Factories.ContainsKey(type);

    public static IEnumerable<string> Types => Factories.Keys;

    public static void Register(string type, Func<Component> factory) => Factories[type] = factory;

    public static bool Unregister(string type) => Factories.Remove(type);

    public static Component Create(string type) =>
        Factories.TryGetValue(type, out var f) ? f() : throw new ArgumentException($"Componente desconocido: '{type}' (disponibles: {string.Join(", ", Factories.Keys)})");
}
