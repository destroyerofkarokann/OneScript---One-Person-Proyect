using System.Numerics;
using OneScript.Physics;

namespace OneScript.Core;

public struct RaycastHit
{
    public Entity Entity;
    public float Distance;
    public Vector3 Point;
    public Vector3 Normal;
}

public interface ISceneRaycaster
{
    bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit hit, Entity? ignore = null, bool includeTriggers = false);
}

public sealed class SceneQuery : ISceneRaycaster
{
    readonly SceneManager _scene;

    public SceneQuery(SceneManager scene) => _scene = scene;

    public bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit hit, Entity? ignore = null, bool includeTriggers = false)
    {
        hit = default;
        float len = direction.Length();
        if (len < 1e-6f) return false;
        var dir = direction / len;
        float best = maxDistance;
        bool found = false;
        var list = _scene.Entities;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            var c = e.GetComponent<Collider>();
            if (c == null || !c.Enabled || (c.IsTrigger && !includeTriggers)) continue;
            if (!e.ActiveInHierarchy || e.IsDescendantOf(ignore)) continue;
            if (c.Shape != ColliderShape.Sphere && (!MathUtil.RayBox(origin, dir, c.WorldBounds, out float near) || near > best)) continue;
            if (!ShapeData.From(c).Raycast(origin, dir, out float d, out var normal) || d > best) continue;
            best = d;
            found = true;
            hit = new RaycastHit { Entity = e, Distance = d, Point = origin + dir * d, Normal = normal };
        }
        return found;
    }
}
