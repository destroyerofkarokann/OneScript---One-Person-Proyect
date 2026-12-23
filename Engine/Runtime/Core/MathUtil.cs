using System.Numerics;
using Raylib_cs;

namespace OneScript.Core;

public static class MathUtil
{
    public const float Deg2Rad = MathF.PI / 180f;
    public const float Rad2Deg = 180f / MathF.PI;

    public static Quaternion FromEuler(Vector3 degrees) =>
        Quaternion.CreateFromYawPitchRoll(degrees.Y * Deg2Rad, degrees.X * Deg2Rad, degrees.Z * Deg2Rad);

    public static Vector3 ToEuler(Quaternion q)
    {
        float sinp = 2f * (q.W * q.X - q.Y * q.Z);
        float pitch = MathF.Abs(sinp) >= 1f ? MathF.CopySign(MathF.PI / 2f, sinp) : MathF.Asin(sinp);
        float yaw = MathF.Atan2(2f * (q.W * q.Y + q.X * q.Z), 1f - 2f * (q.X * q.X + q.Y * q.Y));
        float roll = MathF.Atan2(2f * (q.W * q.Z + q.X * q.Y), 1f - 2f * (q.X * q.X + q.Z * q.Z));
        return new Vector3(pitch, yaw, roll) * Rad2Deg;
    }

    public static Matrix4x4 Trs(Vector3 position, Quaternion rotation, Vector3 scale) =>
        Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);

    public static Matrix4x4 ToRaylib(in Matrix4x4 m) => Matrix4x4.Transpose(m);

    public static BoundingBox TransformBounds(BoundingBox b, in Matrix4x4 m)
    {
        var center = (b.Min + b.Max) * 0.5f;
        var extent = (b.Max - b.Min) * 0.5f;
        var c = Vector3.Transform(center, m);
        var e = new Vector3(
            MathF.Abs(m.M11) * extent.X + MathF.Abs(m.M21) * extent.Y + MathF.Abs(m.M31) * extent.Z,
            MathF.Abs(m.M12) * extent.X + MathF.Abs(m.M22) * extent.Y + MathF.Abs(m.M32) * extent.Z,
            MathF.Abs(m.M13) * extent.X + MathF.Abs(m.M23) * extent.Y + MathF.Abs(m.M33) * extent.Z);
        return new BoundingBox(c - e, c + e);
    }

    public static bool RayBox(Vector3 origin, Vector3 dir, BoundingBox b, out float distance)
    {
        distance = 0;
        float tMin = 0, tMax = float.MaxValue;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = origin[axis], d = dir[axis], min = b.Min[axis], max = b.Max[axis];
            if (MathF.Abs(d) < 1e-8f)
            {
                if (o < min || o > max) return false;
                continue;
            }
            float inv = 1f / d;
            float t1 = (min - o) * inv, t2 = (max - o) * inv;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);
            if (tMin > tMax) return false;
        }
        distance = tMin;
        return true;
    }

    public static bool RaySphere(Vector3 origin, Vector3 dir, Vector3 center, float radius, out float distance)
    {
        distance = 0;
        var oc = origin - center;
        float b = Vector3.Dot(oc, dir);
        float c = oc.LengthSquared() - radius * radius;
        if (c > 0 && b > 0) return false;
        float disc = b * b - c;
        if (disc < 0) return false;
        distance = MathF.Max(0, -b - MathF.Sqrt(disc));
        return true;
    }

    public static float Damp(float lambda, float dt) => 1f - MathF.Exp(-lambda * dt);

    public static float MaxScale(in Matrix4x4 m) => MathF.Max(
        new Vector3(m.M11, m.M12, m.M13).Length(),
        MathF.Max(new Vector3(m.M21, m.M22, m.M23).Length(), new Vector3(m.M31, m.M32, m.M33).Length()));
}
