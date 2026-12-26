using System.Numerics;
using System.Text.Json;
using OneScript.Core;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Anim;

public static class RigLayout
{
    public const int BoneCount = 6;
    public static readonly string[] Bones = { "Torso", "Cabeza", "Brazo_Izq", "Brazo_Der", "Pierna_Izq", "Pierna_Der" };
    public static readonly int[] Parent = { -1, 0, 0, 0, -1, -1 };

    public static readonly Vector3[] Pivot =
    {
        new(0, 0.8f, 0), new(0, 0.7f, 0), new(0.48f, 0.65f, 0), new(-0.48f, 0.65f, 0), new(0.19f, 0.8f, 0), new(-0.19f, 0.8f, 0)
    };

    public static readonly Vector3[] MeshOffset =
    {
        new(0, 0.35f, 0), new(0, 0.25f, 0), new(0, -0.32f, 0), new(0, -0.32f, 0), new(0, -0.4f, 0), new(0, -0.4f, 0)
    };

    public static readonly Vector3[] MeshSize =
    {
        new(0.7f, 0.7f, 0.35f), new(0.45f, 0.45f, 0.45f), new(0.22f, 0.7f, 0.22f), new(0.22f, 0.7f, 0.22f), new(0.28f, 0.8f, 0.28f), new(0.28f, 0.8f, 0.28f)
    };

    public static readonly Color[] DefaultColors =
    {
        new(70, 110, 200, 255), new(236, 200, 170, 255), new(236, 200, 170, 255), new(236, 200, 170, 255), new(60, 64, 76, 255), new(60, 64, 76, 255)
    };

    public static readonly (string Name, int Bone, Vector3 Offset)[] Sockets =
    {
        ("Mano_Izq", 2, new(0, -0.68f, 0)),
        ("Mano_Der", 3, new(0, -0.68f, 0)),
        ("Cabeza_Top", 1, new(0, 0.5f, 0)),
        ("Espalda", 0, new(0, 0.45f, -0.2f)),
        ("Pie_Izq", 4, new(0, -0.8f, 0.05f)),
        ("Pie_Der", 5, new(0, -0.8f, 0.05f)),
    };

    static readonly Dictionary<string, int> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["torso"] = 0, ["body"] = 0, ["chest"] = 0,
        ["cabeza"] = 1, ["head"] = 1,
        ["brazo_izq"] = 2, ["brazoizq"] = 2, ["arm_l"] = 2, ["left_arm"] = 2, ["leftarm"] = 2,
        ["brazo_der"] = 3, ["brazoder"] = 3, ["arm_r"] = 3, ["right_arm"] = 3, ["rightarm"] = 3,
        ["pierna_izq"] = 4, ["piernaizq"] = 4, ["leg_l"] = 4, ["left_leg"] = 4, ["leftleg"] = 4,
        ["pierna_der"] = 5, ["piernader"] = 5, ["leg_r"] = 5, ["right_leg"] = 5, ["rightleg"] = 5,
    };

    public static int IndexOf(string name) => Aliases.TryGetValue(name.Trim(), out int i) ? i : -1;

    public static int SocketIndex(string name)
    {
        for (int i = 0; i < Sockets.Length; i++)
            if (string.Equals(Sockets[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}

public enum RigPartKind { Bone, Visual, Socket }

public sealed class RigBone : Component
{
    public override string TypeName => "RigBone";
    public string Bone = "";
    public RigPartKind Kind;

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteString("bone", Bone);
        w.WriteString("kind", Kind.ToString().ToLowerInvariant());
    }

    public override void Read(JsonElement d)
    {
        Bone = d.Str("bone", Bone);
        if (d.Has("kind")) Kind = Enum.TryParse<RigPartKind>(d.Str("kind"), true, out var k) ? k : throw JsonUtil.Bad("kind", "bone, visual o socket");
    }
}

public sealed class UniversalRig : Component, IAfterApply
{
    public override string TypeName => "Rig";

    public readonly Color[] Colors = (Color[])RigLayout.DefaultColors.Clone();
    public readonly string[] Models = new string[RigLayout.BoneCount];
    public Shading Shading = Shading.Cel;
    public float Outline = 0.02f;
    public Color OutlineColor = Color.Black;
    public Color RimColor = Color.White;
    public float RimIntensity = 0.25f;
    public float RimPower = 3.5f;
    public Color? ShadowTint;

    readonly Entity?[] _bones = new Entity?[RigLayout.BoneCount];
    readonly Entity?[] _visuals = new Entity?[RigLayout.BoneCount];
    readonly Entity?[] _sockets = new Entity?[RigLayout.Sockets.Length];

    public UniversalRig() => Array.Fill(Models, "");

    public void AfterApply() => EnsureBuilt();

    public bool TryGetBones(out Entity?[] bones)
    {
        bones = _bones;
        for (int i = 0; i < _bones.Length; i++)
        {
            if (_bones[i] is { IsDestroyed: false }) continue;
            Resolve();
            for (int k = 0; k < _bones.Length; k++)
                if (_bones[k] is not { IsDestroyed: false }) return false;
            return true;
        }
        return true;
    }

    public Entity? Bone(string name)
    {
        int i = RigLayout.IndexOf(name);
        if (i < 0) return null;
        TryGetBones(out _);
        return _bones[i];
    }

    public Entity Socket(string name)
    {
        int s = RigLayout.SocketIndex(name);
        if (s >= 0)
        {
            if (_sockets[s] is not { IsDestroyed: false }) Resolve();
            if (_sockets[s] is { IsDestroyed: false } socket) return socket;
        }
        if (Bone(name) is { IsDestroyed: false } bone) return bone;
        throw new KeyNotFoundException($"Socket desconocido '{name}' (usa {string.Join(", ", RigLayout.Sockets.Select(x => x.Name))} o un hueso)");
    }

    public void EnsureBuilt()
    {
        if (Entity == null) return;
        Resolve();
        var scene = Entity.Scene;
        for (int i = 0; i < RigLayout.BoneCount; i++)
        {
            if (_bones[i] is { IsDestroyed: false }) continue;
            var parent = RigLayout.Parent[i] >= 0 ? _bones[RigLayout.Parent[i]]! : Entity;
            var bone = scene.Create($"{Entity.Name}.{RigLayout.Bones[i]}", parent);
            bone.Position = RigLayout.Pivot[i];
            bone.AddComponent(new RigBone { Bone = RigLayout.Bones[i], Kind = RigPartKind.Bone });
            _bones[i] = bone;
        }
        for (int i = 0; i < RigLayout.BoneCount; i++)
        {
            if (_visuals[i] is { IsDestroyed: false }) continue;
            var visual = scene.Create($"{_bones[i]!.Name}.mesh", _bones[i]);
            visual.AddComponent(new RigBone { Bone = RigLayout.Bones[i], Kind = RigPartKind.Visual });
            visual.AddComponent(new MeshRenderer());
            _visuals[i] = visual;
        }
        for (int s = 0; s < RigLayout.Sockets.Length; s++)
        {
            if (_sockets[s] is { IsDestroyed: false }) continue;
            var (name, boneIndex, offset) = RigLayout.Sockets[s];
            var socket = scene.Create($"{Entity.Name}.{name}", _bones[boneIndex]);
            socket.Position = offset;
            socket.AddComponent(new RigBone { Bone = name, Kind = RigPartKind.Socket });
            _sockets[s] = socket;
        }
        ApplyVisuals();
    }

    void Resolve()
    {
        Array.Clear(_bones);
        Array.Clear(_visuals);
        Array.Clear(_sockets);
        if (Entity != null) Walk(Entity);
    }

    void Walk(Entity e)
    {
        var children = e.Children;
        for (int c = 0; c < children.Count; c++)
        {
            var child = children[c];
            if (child.IsDestroyed) continue;
            if (child.GetComponent<RigBone>() is { } rb)
            {
                if (rb.Kind == RigPartKind.Socket)
                {
                    int s = RigLayout.SocketIndex(rb.Bone);
                    if (s >= 0) _sockets[s] ??= child;
                }
                else
                {
                    int i = RigLayout.IndexOf(rb.Bone);
                    if (i >= 0)
                    {
                        if (rb.Kind == RigPartKind.Bone) _bones[i] ??= child;
                        else _visuals[i] ??= child;
                    }
                }
            }
            if (child.GetComponent<UniversalRig>() == null) Walk(child);
        }
    }

    public void ApplyVisuals()
    {
        for (int i = 0; i < RigLayout.BoneCount; i++)
        {
            if (_visuals[i] is not { IsDestroyed: false } visual) continue;
            var r = visual.GetComponent<MeshRenderer>();
            if (r == null) continue;
            if (Models[i].Length > 0)
            {
                try
                {
                    r.SetSource(Models[i]);
                    visual.Position = Vector3.Zero;
                    visual.Scale = Vector3.One;
                }
                catch (Exception ex)
                {
                    Log.Warn($"{Entity.Name}: modelo de {RigLayout.Bones[i]} no cargado ({ex.Message})");
                    Models[i] = "";
                }
            }
            if (Models[i].Length == 0)
            {
                r.SetSource("prim:cube");
                visual.Position = RigLayout.MeshOffset[i];
                visual.Scale = RigLayout.MeshSize[i];
            }
            r.Color = Colors[i];
            r.Shading = Shading;
            r.Outline = Outline;
            r.OutlineColor = OutlineColor;
            r.RimColor = RimColor;
            r.RimIntensity = RimIntensity;
            r.RimPower = RimPower;
            r.ShadowTint = ShadowTint;
        }
    }

    public Entity Attach(Entity item, string socket, Vector3? position = null, Quaternion? rotation = null)
    {
        var target = Socket(socket);
        if (item == Entity || Entity.IsDescendantOf(item)) throw new InvalidOperationException("No se puede acoplar la entidad a su propio rig");
        item.SetParent(target);
        item.Position = position ?? Vector3.Zero;
        item.Rotation = rotation ?? Quaternion.Identity;
        return item;
    }

    public void ResetPose()
    {
        if (!TryGetBones(out var bones)) return;
        for (int i = 0; i < bones.Length; i++)
        {
            bones[i]!.Position = RigLayout.Pivot[i];
            bones[i]!.Rotation = Quaternion.Identity;
        }
    }

    public override void Write(Utf8JsonWriter w)
    {
        w.WriteStartObject("colors");
        for (int i = 0; i < RigLayout.BoneCount; i++) w.WriteColor(RigLayout.Bones[i], Colors[i]);
        w.WriteEndObject();
        w.WriteStartObject("models");
        for (int i = 0; i < RigLayout.BoneCount; i++)
            if (Models[i].Length > 0) w.WriteString(RigLayout.Bones[i], Models[i]);
        w.WriteEndObject();
        w.WriteString("shading", Shading.ToString().ToLowerInvariant());
        w.WriteNumber("outline", Outline);
        w.WriteColor("outlineColor", OutlineColor);
        w.WriteColor("rimColor", RimColor);
        w.WriteNumber("rimIntensity", RimIntensity);
        w.WriteNumber("rimPower", RimPower);
        if (ShadowTint is { } tint) w.WriteColor("shadowTint", tint);
    }

    public override void Read(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object) return;
        if (d.Has("colors", out var colors))
            foreach (var p in colors.EnumerateObject())
            {
                int i = RigLayout.IndexOf(p.Name);
                if (i < 0) throw new ArgumentException($"Hueso desconocido '{p.Name}'");
                Colors[i] = colors.Col(p.Name, Colors[i]);
            }
        if (d.Has("color"))
        {
            var c = d.Col("color", Colors[0]);
            Colors[0] = c;
        }
        if (d.Has("skin"))
        {
            var skin = d.Col("skin", Colors[1]);
            Colors[1] = Colors[2] = Colors[3] = skin;
        }
        if (d.Has("legs"))
        {
            var legs = d.Col("legs", Colors[4]);
            Colors[4] = Colors[5] = legs;
        }
        if (d.Has("models", out var models))
            foreach (var p in models.EnumerateObject())
            {
                int i = RigLayout.IndexOf(p.Name);
                if (i < 0) throw new ArgumentException($"Hueso desconocido '{p.Name}'");
                Models[i] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : "";
            }
        if (d.Has("shading")) Shading = MeshRenderer.ParseShading(d.Str("shading"));
        if (d.Has("outline", out var o))
            Outline = o.ValueKind switch { JsonValueKind.True => 0.02f, JsonValueKind.False => 0f, _ => Math.Clamp(d.Num("outline"), 0f, 1f) };
        OutlineColor = d.Col("outlineColor", OutlineColor);
        RimColor = d.Col("rimColor", RimColor);
        RimIntensity = Math.Clamp(d.Num("rimIntensity", RimIntensity), 0f, 5f);
        RimPower = Math.Clamp(d.Num("rimPower", RimPower), 0.1f, 32f);
        ShadowTint = MeshRenderer.ReadTint(d, ShadowTint);
        Enabled = d.Flag("enabled", Enabled);
        if (Entity != null && _visuals[0] != null) ApplyVisuals();
    }
}
