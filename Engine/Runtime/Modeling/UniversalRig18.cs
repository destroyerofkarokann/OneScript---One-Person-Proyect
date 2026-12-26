using System.Numerics;
using System.Text.Json;
using OneScript.Anim;
using OneScript.Core;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Modeling;

public sealed class UniversalRig18 : Component, IAfterApply, IMeshDeformer
{
    public const string BodyName = "Body";

    public override string TypeName => "Rig18";
    protected internal override bool RunInEditMode => true;

    public RigSpec Spec = RigSpec.For(RigPreset.Anime);
    public Shading Shading = Shading.Cel;
    public float Outline = 0.012f;
    public Color OutlineColor = Color.Black;

    readonly Entity?[] _bones = new Entity?[Rig18.BoneCount];
    readonly Matrix4x4[] _model = new Matrix4x4[Rig18.BoneCount];
    readonly Matrix4x4[] _palette = new Matrix4x4[Rig18.BoneCount];
    Entity? _body, _footR;
    RigBody _shape = RigBody.Get(RigSpec.For(RigPreset.Anime));
    ModelAsset? _skinned;
    bool _dirty = true;

    public RigSkeleton Skeleton => _shape.Skeleton;
    public RigBody Shape => _shape;
    public Entity? Body => _body is { IsDestroyed: false } ? _body : null;

    public void AfterApply() => EnsureBuilt();

    bool Complete()
    {
        for (int i = 0; i < _bones.Length; i++)
            if (_bones[i] is not { IsDestroyed: false }) return false;
        return _body is { IsDestroyed: false };
    }

    public bool TryGetBones(out Entity?[] bones)
    {
        bones = _bones;
        if (Complete()) return true;
        Resolve();
        return Complete();
    }

    public Entity Bone(string name)
    {
        if (string.Equals(name, Rig18.EndFootR, StringComparison.OrdinalIgnoreCase) || string.Equals(name, "Pie_Der", StringComparison.OrdinalIgnoreCase))
        {
            if (_footR is not { IsDestroyed: false }) Resolve();
            if (_footR is { IsDestroyed: false } foot) return foot;
        }
        int i = Rig18.Require(name);
        TryGetBones(out _);
        return _bones[i] is { IsDestroyed: false } bone ? bone : throw new InvalidOperationException($"El rig de '{Entity.Name}' no tiene el hueso {Rig18.Bones[i]}");
    }

    public Entity Attach(Entity item, string bone, Vector3? position = null, Quaternion? rotation = null)
    {
        var target = Bone(bone);
        if (item == Entity || Entity.IsDescendantOf(item)) throw new InvalidOperationException("No se puede acoplar la entidad a su propio rig");
        if (item.GetComponent<RigBone>() != null && item.IsDescendantOf(Entity)) throw new InvalidOperationException("No se puede acoplar un hueso del rig");
        item.SetParent(target);
        int i = Rig18.IndexOf(bone);
        item.Position = position ?? (i >= 0 ? Skeleton.AttachOffset(bone, i) : Vector3.Zero);
        item.Rotation = rotation ?? Quaternion.Identity;
        return item;
    }

    public void EnsureBuilt()
    {
        if (Entity == null) return;
        _shape = RigBody.Get(Spec);
        Resolve();
        var scene = Entity.Scene;
        for (int i = 0; i < _bones.Length; i++)
        {
            if (_bones[i] is { IsDestroyed: false }) continue;
            var bone = scene.Create($"{Entity.Name}.{Rig18.Bones[i]}", Rig18.Parent[i] < 0 ? Entity : _bones[Rig18.Parent[i]]!);
            bone.Position = Skeleton.Local[i];
            bone.AddComponent(new RigBone { Bone = Rig18.Bones[i], Kind = RigPartKind.Bone });
            _bones[i] = bone;
        }
        if (_footR is not { IsDestroyed: false })
        {
            _footR = scene.Create($"{Entity.Name}.{Rig18.EndFootR}", _bones[Rig18.ShinR]);
            _footR.AddComponent(new RigBone { Bone = Rig18.EndFootR, Kind = RigPartKind.Socket });
        }
        if (_body is not { IsDestroyed: false })
        {
            _body = scene.Create($"{Entity.Name}.{BodyName}", Entity);
            _body.AddComponent(new RigBone { Bone = BodyName, Kind = RigPartKind.Visual });
            _body.AddComponent(new MeshRenderer { Source = Spec.ToString() });
        }
        ApplyLook();
        ResetPose();
    }

    void Resolve()
    {
        Array.Clear(_bones);
        _body = _footR = null;
        if (Entity != null) Walk(Entity);
        Bind();
    }

    void Walk(Entity e)
    {
        var children = e.Children;
        for (int c = 0; c < children.Count; c++)
        {
            var child = children[c];
            if (child.IsDestroyed) continue;
            if (child.GetComponent<UniversalRig18>() != null) continue;
            if (child.GetComponent<RigBone>() is { } rb)
            {
                if (rb.Kind == RigPartKind.Visual) _body ??= child;
                else if (rb.Kind == RigPartKind.Socket) _footR ??= child;
                else if (Array.IndexOf(Rig18.Bones, rb.Bone) is >= 0 and var i) _bones[i] ??= child;
            }
            Walk(child);
        }
    }

    void Bind()
    {
        if (Body?.GetComponent<MeshRenderer>() is not { } r) return;
        r.Deformer = this;
        _dirty = true;
    }

    public void ApplyLook()
    {
        _shape = RigBody.Get(Spec);
        if (_footR is { IsDestroyed: false }) _footR.Position = Skeleton.FootR - Skeleton.Bind[Rig18.ShinR];
        if (Body?.GetComponent<MeshRenderer>() is not { } r) return;
        r.SetSource(Spec.ToString());
        r.Shading = Shading;
        r.Outline = Outline;
        r.OutlineColor = OutlineColor;
        Bind();
    }

    public void ResetPose()
    {
        if (!TryGetBones(out var bones)) return;
        for (int i = 0; i < bones.Length; i++)
        {
            bones[i]!.Position = Skeleton.Local[i];
            bones[i]!.Rotation = Quaternion.Identity;
        }
    }

    protected internal override void OnUpdate(float dt)
    {
        if (!TryGetBones(out _)) return;
        if (_body!.GetComponent<MeshRenderer>() is { } r && r.Deformer != this) Bind();
    }

    protected internal override void OnDetach()
    {
        if (Body?.GetComponent<MeshRenderer>() is { } r && r.Deformer == this) r.Deformer = null;
    }

    public void Prepare(ModelAsset asset)
    {
        if (asset.Rig == null || !TryGetBones(out var bones)) return;
        _shape = asset.Rig;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (int i = 0; i < bones.Length; i++)
        {
            var b = bones[i]!;
            var local = MathUtil.Trs(b.Position, b.Rotation, b.Scale);
            _model[i] = Rig18.Parent[i] < 0 ? local : local * _model[Rig18.Parent[i]];
            var p = _model[i].Translation;
            var pad = new Vector3(_shape.BoneRadius[i] * MathF.Max(1f, MathUtil.MaxScale(_model[i])));
            min = Vector3.Min(min, p - pad);
            max = Vector3.Max(max, p + pad);
            var skin = Matrix4x4.CreateTranslation(-Skeleton.Bind[i]) * _model[i];
            if (skin == _palette[i]) continue;
            _palette[i] = skin;
            _dirty = true;
        }
        asset.Bounds = new BoundingBox(min, max);
    }

    public unsafe void Deform(ModelAsset asset)
    {
        if (asset.Rig == null || (!_dirty && _skinned == asset)) return;
        _dirty = false;
        _skinned = asset;
        ref var mesh = ref asset.Model.Meshes[0];
        asset.Rig.Skin(_palette, (Vector3*)mesh.Vertices, (Vector3*)mesh.Normals);
        int bytes = mesh.VertexCount * 3 * sizeof(float);
        Raylib.UpdateMeshBuffer(mesh, 0, mesh.Vertices, bytes, 0);
        Raylib.UpdateMeshBuffer(mesh, 2, mesh.Normals, bytes, 0);
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("preset", Spec.Preset.ToString().ToLowerInvariant());
        w.WriteNumber("height", Spec.Height);
        w.WriteStartObject("colors");
        foreach (var c in Enum.GetValues<RigColor>()) w.WriteColor(c.ToString().ToLowerInvariant(), Spec[c]);
        w.WriteEndObject();
        w.WriteString("shading", Shading.ToString().ToLowerInvariant());
        w.WriteNumber("outline", Outline);
        w.WriteColor("outlineColor", OutlineColor);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        Spec = ReadSpec(d, Spec);
        if (d.Has("shading")) Shading = MeshRenderer.ParseShading(d.Str("shading"));
        if (d.Has("outline", out var o))
            Outline = o.ValueKind switch { JsonValueKind.True => 0.012f, JsonValueKind.False => 0f, _ => Math.Clamp(d.Num("outline"), 0f, 1f) };
        OutlineColor = d.Col("outlineColor", OutlineColor);
        Enabled = d.Flag("enabled", Enabled);
        if (Entity == null || Body == null) return;
        ApplyLook();
        ResetPose();
    }

    public static RigSpec ReadSpec(JsonElement d, RigSpec spec)
    {
        if (d.Has("preset"))
        {
            var preset = RigSpec.ParsePreset(d.Str("preset"));
            if (preset != spec.Preset)
            {
                RigSpec old = RigSpec.For(spec.Preset), next = RigSpec.For(preset);
                Color Keep(RigColor c) => spec[c].Equals(old[c]) ? next[c] : spec[c];
                spec = next with
                {
                    Height = spec.Height == old.Height ? next.Height : spec.Height, Skin = Keep(RigColor.Skin), Hair = Keep(RigColor.Hair),
                    Shirt = Keep(RigColor.Shirt), Pants = Keep(RigColor.Pants), Shoes = Keep(RigColor.Shoes), Eyes = Keep(RigColor.Eyes)
                };
            }
        }
        var colors = d.Has("colors", out var set) ? set : d;
        if (colors.ValueKind != JsonValueKind.Object) throw JsonUtil.Bad("colors", "{skin, hair, shirt, pants, shoes, eyes}");
        if (d.Has("colors"))
            foreach (var p in colors.EnumerateObject())
                if (!Enum.TryParse<RigColor>(p.Name, true, out _)) throw new ArgumentException($"Color desconocido '{p.Name}' (usa skin, hair, shirt, pants, shoes, eyes)");
        return (spec with
        {
            Height = d.Num("height", spec.Height), Skin = colors.Col("skin", spec.Skin), Hair = colors.Col("hair", spec.Hair), Shirt = colors.Col("shirt", spec.Shirt),
            Pants = colors.Col("pants", spec.Pants), Shoes = colors.Col("shoes", spec.Shoes), Eyes = colors.Col("eyes", spec.Eyes)
        }).Validated();
    }
}
