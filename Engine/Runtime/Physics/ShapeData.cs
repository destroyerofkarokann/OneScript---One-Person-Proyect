using System.Numerics;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Physics;

public struct ShapeData
{
    public bool Round;
    public Vector3 P0, P1;
    public float Radius;
    public Vector3 Center, X, Y, Z, Half;

    public static ShapeData From(Collider c)
    {
        var m = c.Entity.WorldMatrix;
        var x = Axis(new Vector3(m.M11, m.M12, m.M13), Vector3.UnitX, out float sx);
        var y = Axis(new Vector3(m.M21, m.M22, m.M23), Vector3.UnitY, out float sy);
        var z = Axis(new Vector3(m.M31, m.M32, m.M33), Vector3.UnitZ, out float sz);
        var s = new ShapeData();
        switch (c.Shape)
        {
            case ColliderShape.Sphere:
                s.Round = true;
                s.P0 = s.P1 = c.WorldCenter;
                s.Radius = c.WorldRadius;
                break;
            case ColliderShape.Capsule:
                s.Round = true;
                s.Radius = c.Radius * MathF.Max(sx, sz);
                var arm = y * MathF.Max(c.Height * 0.5f * sy - s.Radius, 0f);
                s.P0 = c.WorldCenter - arm;
                s.P1 = c.WorldCenter + arm;
                break;
            default:
                var b = c.LocalBounds;
                s.Center = Vector3.Transform((b.Min + b.Max) * 0.5f, m);
                s.X = x;
                s.Y = y;
                s.Z = z;
                s.Half = (b.Max - b.Min) * 0.5f * new Vector3(sx, sy, sz);
                break;
        }
        return s;
    }

    public static ShapeData Upright(Collider c)
    {
        var m = c.Entity.WorldMatrix;
        var b = c.LocalBounds;
        var half = (b.Max - b.Min) * 0.5f * new Vector3(
            new Vector3(m.M11, m.M12, m.M13).Length(),
            new Vector3(m.M21, m.M22, m.M23).Length(),
            new Vector3(m.M31, m.M32, m.M33).Length());
        var center = Vector3.Transform((b.Min + b.Max) * 0.5f, m);
        float radius = MathF.Max(MathF.Min(MathF.Min(half.X, half.Z), half.Y), 0.01f);
        var arm = new Vector3(0, half.Y - radius, 0);
        return new ShapeData { Round = true, Radius = radius, P0 = center - arm, P1 = center + arm };
    }

    static Vector3 Axis(Vector3 v, Vector3 fallback, out float scale)
    {
        scale = v.Length();
        return scale > 1e-6f ? v / scale : fallback;
    }

    public void Move(Vector3 delta)
    {
        P0 += delta;
        P1 += delta;
        Center += delta;
    }

    public BoundingBox RoundBounds => new(Vector3.Min(P0, P1) - new Vector3(Radius), Vector3.Max(P0, P1) + new Vector3(Radius));

    public static bool Penetration(in ShapeData a, in ShapeData b, out Vector3 normal, out float depth)
    {
        if (a.Round && b.Round) return RoundRound(a, b, out normal, out depth);
        if (a.Round) return RoundBox(a, b, out normal, out depth);
        if (b.Round)
        {
            bool hit = RoundBox(b, a, out normal, out depth);
            normal = -normal;
            return hit;
        }
        normal = Vector3.UnitY;
        depth = 0;
        return false;
    }

    static bool RoundRound(in ShapeData a, in ShapeData b, out Vector3 normal, out float depth)
    {
        ClosestSegments(a.P0, a.P1, b.P0, b.P1, out var ca, out var cb);
        var d = ca - cb;
        float dist = d.Length();
        depth = a.Radius + b.Radius - dist;
        normal = dist > 1e-5f ? d / dist : Vector3.UnitY;
        return depth > 0;
    }

    static bool RoundBox(in ShapeData a, in ShapeData b, out Vector3 normal, out float depth)
    {
        var p0 = b.ToLocal(a.P0);
        var p1 = b.ToLocal(a.P1);
        var half = b.Half;
        float best = BoxDistanceSq(p0, half), t = 0;
        if (p0 != p1)
        {
            float end = BoxDistanceSq(p1, half);
            if (end < best) { best = end; t = 1; }
            float lo = 0, hi = 1;
            for (int i = 0; i < 18; i++)
            {
                float m1 = lo + (hi - lo) / 3f, m2 = hi - (hi - lo) / 3f;
                if (BoxDistanceSq(Vector3.Lerp(p0, p1, m1), half) <= BoxDistanceSq(Vector3.Lerp(p0, p1, m2), half)) hi = m2;
                else lo = m1;
            }
            float mid = (lo + hi) * 0.5f;
            float dm = BoxDistanceSq(Vector3.Lerp(p0, p1, mid), half);
            if (dm < best - 1e-7f) { best = dm; t = mid; }
        }

        Vector3 local;
        if (best > 1e-9f)
        {
            float dist = MathF.Sqrt(best);
            depth = a.Radius - dist;
            var p = Vector3.Lerp(p0, p1, t);
            local = (p - Vector3.Clamp(p, -half, half)) / dist;
        }
        else
        {
            depth = float.MaxValue;
            local = Vector3.UnitY;
            for (int i = 0; i < 3; i++)
            {
                float up = half[i] - (MathF.Min(p0[i], p1[i]) - a.Radius);
                float down = MathF.Max(p0[i], p1[i]) + a.Radius + half[i];
                if (up < depth) { depth = up; local = Unit(i, 1); }
                if (down < depth) { depth = down; local = Unit(i, -1); }
            }
        }
        normal = b.X * local.X + b.Y * local.Y + b.Z * local.Z;
        return depth > 0;
    }

    static Vector3 Unit(int axis, float sign) => axis switch
    {
        0 => new Vector3(sign, 0, 0),
        1 => new Vector3(0, sign, 0),
        _ => new Vector3(0, 0, sign)
    };

    readonly Vector3 ToLocal(Vector3 p)
    {
        var d = p - Center;
        return new Vector3(Vector3.Dot(d, X), Vector3.Dot(d, Y), Vector3.Dot(d, Z));
    }

    static float BoxDistanceSq(Vector3 p, Vector3 half) => (p - Vector3.Clamp(p, -half, half)).LengthSquared();

    static void ClosestSegments(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out Vector3 c1, out Vector3 c2)
    {
        var d1 = q1 - p1;
        var d2 = q2 - p2;
        var r = p1 - p2;
        float a = d1.LengthSquared(), e = d2.LengthSquared(), f = Vector3.Dot(d2, r);
        float s = 0, t = 0;
        if (a > 1e-8f && e > 1e-8f)
        {
            float c = Vector3.Dot(d1, r), b = Vector3.Dot(d1, d2);
            float denom = a * e - b * b;
            s = denom > 1e-8f ? Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
            t = (b * s + f) / e;
            if (t < 0) { t = 0; s = Math.Clamp(-c / a, 0f, 1f); }
            else if (t > 1) { t = 1; s = Math.Clamp((b - c) / a, 0f, 1f); }
        }
        else if (a > 1e-8f) s = Math.Clamp(-Vector3.Dot(d1, r) / a, 0f, 1f);
        else if (e > 1e-8f) t = Math.Clamp(f / e, 0f, 1f);
        c1 = p1 + d1 * s;
        c2 = p2 + d2 * t;
    }

    public readonly bool Raycast(Vector3 origin, Vector3 dir, out float distance, out Vector3 normal) =>
        Round ? RayRound(origin, dir, out distance, out normal) : RayBox(origin, dir, out distance, out normal);

    readonly bool RayBox(Vector3 origin, Vector3 dir, out float distance, out Vector3 normal)
    {
        var o = ToLocal(origin);
        var d = new Vector3(Vector3.Dot(dir, X), Vector3.Dot(dir, Y), Vector3.Dot(dir, Z));
        float tMin = 0, tMax = float.MaxValue;
        var local = Vector3.Zero;
        distance = 0;
        normal = -dir;
        for (int i = 0; i < 3; i++)
        {
            if (MathF.Abs(d[i]) < 1e-8f)
            {
                if (MathF.Abs(o[i]) > Half[i]) return false;
                continue;
            }
            float inv = 1f / d[i];
            float t1 = (-Half[i] - o[i]) * inv, t2 = (Half[i] - o[i]) * inv;
            if (t1 > t2) (t1, t2) = (t2, t1);
            if (t1 > tMin)
            {
                tMin = t1;
                local = Unit(i, d[i] > 0 ? -1 : 1);
            }
            tMax = MathF.Min(tMax, t2);
            if (tMin > tMax) return false;
        }
        distance = tMin;
        if (local != Vector3.Zero) normal = X * local.X + Y * local.Y + Z * local.Z;
        return true;
    }

    readonly bool RayRound(Vector3 origin, Vector3 dir, out float distance, out Vector3 normal)
    {
        distance = 0;
        normal = -dir;
        var axis = P1 - P0;
        float len2 = axis.LengthSquared();
        if ((origin - OnAxis(origin)).LengthSquared() <= Radius * Radius) return true;

        Vector3 cap;
        if (len2 < 1e-8f) cap = P0;
        else
        {
            var oa = origin - P0;
            float bard = Vector3.Dot(axis, dir), baoa = Vector3.Dot(axis, oa);
            float a = len2 - bard * bard;
            if (a < 1e-7f * len2) cap = bard > 0 ? P0 : P1;
            else
            {
                float b = len2 * Vector3.Dot(dir, oa) - baoa * bard;
                float c = len2 * oa.LengthSquared() - baoa * baoa - Radius * Radius * len2;
                float h = b * b - a * c;
                if (h < 0) return false;
                float t = (-b - MathF.Sqrt(h)) / a;
                float y = baoa + t * bard;
                if (y > 0 && y < len2)
                {
                    if (t < 0) return false;
                    distance = t;
                    var p = origin + dir * t;
                    normal = Vector3.Normalize(p - OnAxis(p));
                    return true;
                }
                cap = y <= 0 ? P0 : P1;
            }
        }
        if (!MathUtil.RaySphere(origin, dir, cap, Radius, out distance)) return false;
        normal = Vector3.Normalize(origin + dir * distance - cap);
        return true;
    }

    readonly Vector3 OnAxis(Vector3 p)
    {
        var axis = P1 - P0;
        float len2 = axis.LengthSquared();
        return len2 < 1e-8f ? P0 : P0 + axis * Math.Clamp(Vector3.Dot(p - P0, axis) / len2, 0f, 1f);
    }
}
