using System.Numerics;

namespace OneScript.Core;

public sealed class Entity
{
    readonly List<Entity> _children = new();
    readonly List<Component> _components = new(4);

    internal Entity(SceneManager scene, int id, string name)
    {
        Scene = scene;
        Id = id;
        Name = name;
    }

    public SceneManager Scene { get; }
    public int Id { get; }
    public string Name { get; internal set; }
    public string Tag = "";
    public int Layer;
    public bool Active = true;
    public bool IsDestroyed { get; internal set; }

    public Vector3 Position;
    public Quaternion Rotation = Quaternion.Identity;
    public Vector3 Scale = Vector3.One;

    public Matrix4x4 WorldMatrix { get; private set; } = Matrix4x4.Identity;

    public Entity? Parent { get; private set; }
    public IReadOnlyList<Entity> Children => _children;
    public IReadOnlyList<Component> Components => _components;

    public Vector3 EulerAngles
    {
        get => MathUtil.ToEuler(Rotation);
        set => Rotation = MathUtil.FromEuler(value);
    }

    public Matrix4x4 LocalMatrix => MathUtil.Trs(Position, Rotation, Scale);
    public Vector3 WorldPosition => WorldMatrix.Translation;
    public Vector3 Forward => SafeNormalize(Vector3.TransformNormal(Vector3.UnitZ, WorldMatrix), Vector3.UnitZ);
    public Vector3 Right => SafeNormalize(Vector3.TransformNormal(-Vector3.UnitX, WorldMatrix), -Vector3.UnitX);
    public Vector3 Up => SafeNormalize(Vector3.TransformNormal(Vector3.UnitY, WorldMatrix), Vector3.UnitY);

    public bool ActiveInHierarchy
    {
        get
        {
            for (var e = this; e != null; e = e.Parent)
                if (!e.Active) return false;
            return true;
        }
    }

    public Quaternion WorldRotation =>
        Matrix4x4.Decompose(WorldMatrix, out _, out var r, out _) ? r : Rotation;

    public bool IsDescendantOf(Entity? other)
    {
        if (other == null) return false;
        for (var e = this; e != null; e = e.Parent)
            if (e == other) return true;
        return false;
    }

    public void SetParent(Entity? parent, bool keepWorld = false)
    {
        if (parent == Parent) return;
        if (parent != null)
        {
            if (parent.Scene != Scene) throw new InvalidOperationException("El padre pertenece a otra escena");
            if (parent.IsDescendantOf(this)) throw new InvalidOperationException($"'{parent.Name}' es hijo de '{Name}': ciclo no permitido");
        }
        var world = WorldMatrix;
        Parent?._children.Remove(this);
        Parent = parent;
        parent?._children.Add(this);
        if (keepWorld)
        {
            var local = parent != null && Matrix4x4.Invert(parent.WorldMatrix, out var inv) ? world * inv : world;
            if (Matrix4x4.Decompose(local, out var s, out var r, out var t))
            {
                Scale = s;
                Rotation = Quaternion.Normalize(r);
                Position = t;
            }
        }
    }

    public T AddComponent<T>(T component) where T : Component
    {
        if (component.Entity != null) throw new InvalidOperationException("El componente ya pertenece a otra entidad");
        if (GetComponent(component.TypeName) != null)
            throw new InvalidOperationException($"'{Name}' ya tiene un componente {component.TypeName}");
        component.Entity = this;
        _components.Add(component);
        try
        {
            component.OnAttach();
        }
        catch
        {
            _components.Remove(component);
            component.Entity = null!;
            throw;
        }
        return component;
    }

    public T? GetComponent<T>() where T : Component
    {
        for (int i = 0; i < _components.Count; i++)
            if (_components[i] is T t) return t;
        return null;
    }

    public Component? GetComponent(string typeName)
    {
        for (int i = 0; i < _components.Count; i++)
            if (string.Equals(_components[i].TypeName, typeName, StringComparison.OrdinalIgnoreCase)) return _components[i];
        return null;
    }

    public bool RemoveComponent(Component component)
    {
        if (!_components.Remove(component)) return false;
        try { component.OnDetach(); }
        catch (Exception ex) { Log.Exception($"{Name}.{component.TypeName}.OnDetach", ex); }
        component.Entity = null!;
        return true;
    }

    internal int IndexOfChild(Entity child) => _children.IndexOf(child);

    internal void MoveChild(Entity child, int index)
    {
        if (!_children.Remove(child)) return;
        _children.Insert(Math.Clamp(index, 0, _children.Count), child);
    }

    internal void MoveComponent(Component component, int index)
    {
        if (!_components.Remove(component)) return;
        _components.Insert(Math.Clamp(index, 0, _components.Count), component);
    }

    internal void DetachAllComponents()

    {
        for (int i = _components.Count - 1; i >= 0; i--) RemoveComponent(_components[i]);
    }

    internal void DetachFromParent()
    {
        Parent?._children.Remove(this);
        Parent = null;
    }

    internal void ComputeWorld(in Matrix4x4 parent)
    {
        WorldMatrix = LocalMatrix * parent;
        var world = WorldMatrix;
        for (int i = 0; i < _children.Count; i++) _children[i].ComputeWorld(world);
    }

    static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
    {
        float len = v.Length();
        return len > 1e-6f ? v / len : fallback;
    }

    public override string ToString() => $"{Name}#{Id}";
}
