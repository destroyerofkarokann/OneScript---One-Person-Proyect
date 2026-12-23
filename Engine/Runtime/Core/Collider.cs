using System.Numerics;
using System.Text.Json;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Core;

public enum ColliderShape { Box, Sphere, Capsule, Mesh }

public sealed class Collider : Component
{
    public override string TypeName => "Collider";

    public ColliderShape Shape = ColliderShape.Box;
    public Vector3 Center;
    public Vector3 Size = Vector3.One;
    public float Radius = 0.5f;
    public float Height = 2f;
    public bool IsTrigger;

    public BoundingBox LocalBounds
    {
        get
        {
            switch (Shape)
            {
                case ColliderShape.Sphere:
                    return new BoundingBox(Center - new Vector3(Radius), Center + new Vector3(Radius));
                case ColliderShape.Capsule:
                    var half = new Vector3(Radius, MathF.Max(Height * 0.5f, Radius), Radius);
                    return new BoundingBox(Center - half, Center + half);
                case ColliderShape.Mesh when Entity?.GetComponent<MeshRenderer>()?.Asset is { } asset:
                    return MathUtil.TransformBounds(asset.Bounds, asset.BaseTransform);
                default:
                    return new BoundingBox(Center - Size * 0.5f, Center + Size * 0.5f);
            }
        }
    }

    public BoundingBox WorldBounds => MathUtil.TransformBounds(LocalBounds, Entity.WorldMatrix);

    public Vector3 WorldCenter => Vector3.Transform(Center, Entity.WorldMatrix);

    public float WorldRadius => Radius * MathUtil.MaxScale(Entity.WorldMatrix);

    public void FitTo(MeshRenderer renderer)
    {
        if (renderer.Asset == null) return;
        var b = MathUtil.TransformBounds(renderer.Asset.Bounds, renderer.Asset.BaseTransform);
        Center = (b.Min + b.Max) * 0.5f;
        Size = b.Max - b.Min;
        Radius = MathF.Max(Size.X, MathF.Max(Size.Y, Size.Z)) * 0.5f;
        Height = Size.Y;
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("shape", Shape.ToString().ToLowerInvariant());
        w.WriteVec3("center", Center);
        w.WriteVec3("size", Size);
        w.WriteNumber("radius", Radius);
        w.WriteNumber("height", Height);
        w.WriteBoolean("trigger", IsTrigger);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        if (d.Has("shape"))
            Shape = Enum.TryParse<ColliderShape>(d.Str("shape"), true, out var s) ? s : throw JsonUtil.Bad("shape", "box, sphere, capsule o mesh");
        Center = d.Vec3("center", Center);
        Size = d.Scale3("size", Size);
        Radius = d.Num("radius", Radius);
        Height = d.Num("height", Height);
        IsTrigger = d.Flag("trigger", IsTrigger);
        Enabled = d.Flag("enabled", Enabled);
    }
}
