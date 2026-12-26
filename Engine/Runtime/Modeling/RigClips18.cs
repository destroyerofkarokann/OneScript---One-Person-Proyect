using System.Numerics;
using OneScript.Core;

namespace OneScript.Modeling;

public enum RigClip { Idle, Walk, Run, Jump, Attack }

public sealed class Pose18
{
    public readonly Quaternion[] Rotation = new Quaternion[Rig18.BoneCount];
    public Vector3 Root;

    public Pose18() => Clear();

    public void Clear()
    {
        Array.Fill(Rotation, Quaternion.Identity);
        Root = Vector3.Zero;
    }
}

public static class RigClips
{
    public const float AttackHit = 0.46f;

    public static bool Loops(RigClip c) => c is RigClip.Idle or RigClip.Walk or RigClip.Run;

    public static float Stride(RigClip c, RigSkeleton k) => (k.Thigh + k.Shin) * (c == RigClip.Run ? 3.4f : 1.75f);

    public static float Duration(RigClip c, RigSkeleton k) => c switch { RigClip.Idle => 2.6f, RigClip.Walk => 1f, RigClip.Run => 0.62f, RigClip.Jump => 0.9f, _ => 0.6f };

    static Quaternion E(float x, float y = 0, float z = 0) => MathUtil.FromEuler(new Vector3(x, y, z));

    static float Wave(float p) => MathF.Sin(p * MathF.Tau);

    static float Ease(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    static float Keys(float t, ReadOnlySpan<float> times, ReadOnlySpan<float> values)
    {
        if (t <= times[0]) return values[0];
        for (int i = 1; i < times.Length; i++)
            if (t <= times[i]) return float.Lerp(values[i - 1], values[i], Ease((t - times[i - 1]) / (times[i] - times[i - 1])));
        return values[^1];
    }

    public static void Sample(RigClip clip, float p, float amount, RigSkeleton k, Pose18 o)
    {
        o.Clear();
        switch (clip)
        {
            case RigClip.Idle: Idle(p, amount, k, o); break;
            case RigClip.Walk: Gait(p, amount, k, o, false); break;
            case RigClip.Run: Gait(p, amount, k, o, true); break;
            case RigClip.Jump: Jump(p, k, o); break;
            default: Attack(p, k, o); break;
        }
    }

    static void Idle(float p, float amount, RigSkeleton k, Pose18 o)
    {
        float s = Wave(p) * amount, c = Wave(p + 0.18f) * amount;
        var r = o.Rotation;
        r[Rig18.Spine] = E(1f + s * 0.8f);
        r[Rig18.Chest] = E(-1f - s * 1.6f);
        r[Rig18.Neck] = E(1.5f);
        r[Rig18.Head] = E(-1.5f + c * 1.2f, Wave(p * 1f + 0.4f) * 1.5f * amount);
        r[Rig18.ShoulderL] = E(0, 0, 1.5f * s);
        r[Rig18.ShoulderR] = E(0, 0, -1.5f * s);
        r[Rig18.UpperArmL] = E(4f + c * 1.5f, 0, -4f + s * 1.5f);
        r[Rig18.UpperArmR] = E(4f + c * 1.5f, 0, 4f - s * 1.5f);
        r[Rig18.ForearmL] = E(-14f - c * 2f);
        r[Rig18.ForearmR] = E(-14f - c * 2f);
        o.Root = new Vector3(0, s * k.Height * 0.0015f, 0);
    }

    static void Gait(float p, float amount, RigSkeleton k, Pose18 o, bool run)
    {
        float swing = (run ? 46f : 27f) * amount, bend = (run ? 88f : 48f) * amount, rest = run ? 14f : 5f, lead = run ? 8f : 0f;
        float cos = MathF.Cos(p * MathF.Tau);
        var r = o.Rotation;
        float tl = -swing * cos - lead, tr = swing * cos - lead;
        float sl = rest + bend * Lift(p), sr = rest + bend * Lift(p + 0.5f);
        r[Rig18.ThighL] = E(tl);
        r[Rig18.ThighR] = E(tr);
        r[Rig18.ShinL] = E(sl);
        r[Rig18.ShinR] = E(sr);
        r[Rig18.Pelvis] = E(0, -5f * cos * amount, 0);
        r[Rig18.Spine] = E(run ? 9f : 2f, 3f * cos * amount);
        r[Rig18.Chest] = E(run ? 5f : 1f, (run ? 14f : 8f) * cos * amount);
        r[Rig18.Head] = E(run ? -11f : -2f, -(run ? 10f : 5f) * cos * amount);
        float arm = (run ? 44f : 24f) * amount, flex = run ? 82f : 18f;
        r[Rig18.UpperArmL] = E(arm * cos + (run ? 8f : 2f), 0, run ? 2f : -5f);
        r[Rig18.UpperArmR] = E(-arm * cos + (run ? 8f : 2f), 0, run ? -2f : 5f);
        r[Rig18.ForearmL] = E(-flex + arm * 0.35f * cos);
        r[Rig18.ForearmR] = E(-flex - arm * 0.35f * cos);
        float down = MathF.Max(Reach(k, tl, sl), Reach(k, tr, sr)) - k.Thigh - k.Shin;
        float hop = run ? MathF.Pow(MathF.Abs(Wave(p + 0.09f)), 1.5f) * k.Height * 0.028f * amount : 0f;
        o.Root = new Vector3(run ? 0f : Wave(p) * k.Height * 0.006f * amount, down + hop, 0);
    }

    static float Lift(float p)
    {
        p -= MathF.Floor(p);
        return p is < 0.42f ? 0f : MathF.Pow(MathF.Sin((p - 0.42f) / 0.58f * MathF.PI), 1.3f);
    }

    static float Reach(RigSkeleton k, float thigh, float shin) =>
        k.Thigh * MathF.Cos(thigh * MathUtil.Deg2Rad) + k.Shin * MathF.Cos((thigh + shin) * MathUtil.Deg2Rad);

    static void Jump(float t, RigSkeleton k, Pose18 o)
    {
        ReadOnlySpan<float> at = stackalloc float[] { 0f, 0.14f, 0.3f, 0.5f, 0.72f, 0.86f, 1f };
        float K(ReadOnlySpan<float> times, float a, float b, float c, float d, float e, float f, float g) => Keys(t, times, stackalloc float[] { a, b, c, d, e, f, g });
        var r = o.Rotation;
        float tl = K(at, 0, -52, -8, -46, -20, -44, 0), sl = K(at, 0, 86, 12, 78, 26, 74, 0);
        float tr = K(at, 0, -52, 10, -14, -10, -44, 0), sr = K(at, 0, 86, 22, 52, 22, 74, 0);
        r[Rig18.ThighL] = E(tl);
        r[Rig18.ShinL] = E(sl);
        r[Rig18.FootL] = E(K(at, 0, -34, 28, 18, 8, -30, 0));
        r[Rig18.ThighR] = E(tr);
        r[Rig18.ShinR] = E(sr);
        r[Rig18.Spine] = E(K(at, 1, 18, -4, 4, 2, 16, 1));
        r[Rig18.Chest] = E(K(at, -1, 10, -6, 2, 0, 8, -1));
        r[Rig18.Head] = E(K(at, 0, -18, 2, -4, 6, -16, 0));
        float swing = K(at, 4, 42, -128, -70, -48, 24, 4), open = K(at, -4, 6, 18, 44, 56, 14, -4), flex = K(at, -14, -30, -22, -34, -22, -36, -14);
        r[Rig18.UpperArmL] = E(swing, 0, open);
        r[Rig18.UpperArmR] = E(swing, 0, -open);
        r[Rig18.ForearmL] = E(flex);
        r[Rig18.ForearmR] = E(flex);
        float ground = MathF.Max(Reach(k, tl, sl), Reach(k, tr, sr)) - k.Thigh - k.Shin;
        float air = Math.Clamp(MathF.Min((t - 0.14f) / 0.14f, (0.86f - t) / 0.12f), 0f, 1f);
        o.Root = new Vector3(0, ground * (1f - Ease(air)), 0);
    }

    static void Attack(float t, RigSkeleton k, Pose18 o)
    {
        ReadOnlySpan<float> at = stackalloc float[] { 0f, 0.28f, AttackHit, 0.64f, 1f };
        float K(ReadOnlySpan<float> times, float a, float b, float c, float d, float e) => Keys(t, times, stackalloc float[] { a, b, c, d, e });
        var r = o.Rotation;
        float tl = K(at, 0, -8, -34, -34, 0), sl = K(at, 0, 14, 34, 36, 0), tr = K(at, 0, 4, 22, 22, 0), sr = K(at, 0, 16, 14, 16, 0);
        r[Rig18.ThighL] = E(tl);
        r[Rig18.ShinL] = E(sl);
        r[Rig18.ThighR] = E(tr);
        r[Rig18.ShinR] = E(sr);
        r[Rig18.Pelvis] = E(0, K(at, 0, -10, 12, 14, 0));
        r[Rig18.Spine] = E(K(at, 1, -8, 14, 16, 1), K(at, 0, -14, 14, 18, 0));
        r[Rig18.Chest] = E(K(at, -1, -8, 10, 12, -1), K(at, 0, -26, 24, 30, 0));
        r[Rig18.Head] = E(K(at, 0, 8, -14, -14, 0), K(at, 0, 30, -26, -34, 0));
        r[Rig18.UpperArmR] = E(K(at, 4, -168, -72, -28, 4), 0, K(at, 4, -18, 6, 26, 4));
        r[Rig18.ForearmR] = E(K(at, -14, -78, -8, -14, -14));
        r[Rig18.HandR] = E(K(at, 0, -20, 24, 18, 0));
        r[Rig18.UpperArmL] = E(K(at, 4, -48, 30, 36, 4), 0, K(at, -4, 16, 24, 18, -4));
        r[Rig18.ForearmL] = E(K(at, -14, -58, -64, -52, -14));
        o.Root = new Vector3(0, MathF.Max(Reach(k, tl, sl), Reach(k, tr, sr)) - k.Thigh - k.Shin, 0);
    }
}
