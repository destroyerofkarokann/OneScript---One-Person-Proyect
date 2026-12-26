using System.Numerics;

namespace OneScript.Procedural;

public readonly record struct VoronoiCell(float F1, float F2, uint Id)
{
    public float Edge => F2 - F1;
}

public static class Noise
{
    const float Diagonal = 0.70710678f;

    static readonly Vector2[] Gradients2 =
    {
        new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
        new(Diagonal, Diagonal), new(-Diagonal, Diagonal), new(Diagonal, -Diagonal), new(-Diagonal, -Diagonal)
    };

    static readonly Vector3[] Gradients3 =
    {
        new(1, 1, 0), new(-1, 1, 0), new(1, -1, 0), new(-1, -1, 0),
        new(1, 0, 1), new(-1, 0, 1), new(1, 0, -1), new(-1, 0, -1),
        new(0, 1, 1), new(0, -1, 1), new(0, 1, -1), new(0, -1, -1),
        new(1, 1, 0), new(-1, 1, 0), new(0, -1, 1), new(0, -1, -1)
    };

    public static uint Hash(int x, int y, int z, int seed)
    {
        unchecked
        {
            uint h = (uint)seed * 0x9E3779B1u ^ (uint)x * 0x85EBCA77u ^ (uint)y * 0xC2B2AE3Du ^ (uint)z * 0x27D4EB2Fu;
            h ^= h >> 15;
            h *= 0x2C1B3C6Du;
            h ^= h >> 12;
            h *= 0x297A2D39u;
            return h ^ (h >> 15);
        }
    }

    public static float Unit(uint hash) => (hash >> 8) * (1f / 16777216f);

    public static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    static int Wrap(int v, int period)
    {
        if (period <= 0) return v;
        int m = v % period;
        return m < 0 ? m + period : m;
    }

    static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

    static float Lerp(float a, float b, float t) => a + (b - a) * t;

    public static float Perlin(float x, float y, int seed = 0, int periodX = 0, int periodY = 0)
    {
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
        float xf = x - xi, yf = y - yi;
        int x0 = Wrap(xi, periodX), x1 = Wrap(xi + 1, periodX);
        int y0 = Wrap(yi, periodY), y1 = Wrap(yi + 1, periodY);
        float u = Fade(xf), v = Fade(yf);
        float top = Lerp(Corner(x0, y0, xf, yf, seed), Corner(x1, y0, xf - 1, yf, seed), u);
        float bottom = Lerp(Corner(x0, y1, xf, yf - 1, seed), Corner(x1, y1, xf - 1, yf - 1, seed), u);
        return Math.Clamp(Lerp(top, bottom, v) * 1.41421356f, -1f, 1f);
    }

    static float Corner(int x, int y, float dx, float dy, int seed)
    {
        var g = Gradients2[Hash(x, y, 0, seed) & 7];
        return g.X * dx + g.Y * dy;
    }

    public static float Perlin(float x, float y, float z, int seed = 0, int period = 0)
    {
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y), zi = (int)MathF.Floor(z);
        float xf = x - xi, yf = y - yi, zf = z - zi;
        float u = Fade(xf), v = Fade(yf), w = Fade(zf);
        float near = 0, far = 0;
        for (int k = 0; k < 2; k++)
        {
            int cz = Wrap(zi + k, period);
            float a = Lerp(Corner(Wrap(xi, period), Wrap(yi, period), cz, xf, yf, zf - k, seed), Corner(Wrap(xi + 1, period), Wrap(yi, period), cz, xf - 1, yf, zf - k, seed), u);
            float b = Lerp(Corner(Wrap(xi, period), Wrap(yi + 1, period), cz, xf, yf - 1, zf - k, seed), Corner(Wrap(xi + 1, period), Wrap(yi + 1, period), cz, xf - 1, yf - 1, zf - k, seed), u);
            if (k == 0) near = Lerp(a, b, v);
            else far = Lerp(a, b, v);
        }
        return Math.Clamp(Lerp(near, far, w), -1f, 1f);
    }

    static float Corner(int x, int y, int z, float dx, float dy, float dz, int seed)
    {
        var g = Gradients3[Hash(x, y, z, seed) & 15];
        return g.X * dx + g.Y * dy + g.Z * dz;
    }

    public static float Simplex(float x, float y, int seed = 0)
    {
        const float F = 0.36602540f, G = 0.21132487f;
        float s = (x + y) * F;
        int i = (int)MathF.Floor(x + s), j = (int)MathF.Floor(y + s);
        float t = (i + j) * G;
        float x0 = x - (i - t), y0 = y - (j - t);
        int i1 = x0 > y0 ? 1 : 0, j1 = 1 - i1;
        float sum = Kernel(i, j, x0, y0, seed)
            + Kernel(i + i1, j + j1, x0 - i1 + G, y0 - j1 + G, seed)
            + Kernel(i + 1, j + 1, x0 - 1 + 2 * G, y0 - 1 + 2 * G, seed);
        return Math.Clamp(sum * 99.2f, -1f, 1f);
    }

    static float Kernel(int i, int j, float dx, float dy, int seed)
    {
        float t = 0.5f - dx * dx - dy * dy;
        if (t <= 0) return 0;
        t *= t;
        return t * t * Corner(i, j, dx, dy, seed);
    }

    public static VoronoiCell Voronoi(float x, float y, int seed = 0, int periodX = 0, int periodY = 0)
    {
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
        float f1 = float.MaxValue, f2 = float.MaxValue;
        uint id = 0;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            int cx = xi + dx, cy = yi + dy;
            uint h = Hash(Wrap(cx, periodX), Wrap(cy, periodY), 1, seed);
            float px = cx + Unit(h) - x;
            float py = cy + Unit(Hash((int)h, 17, 2, seed)) - y;
            float d = px * px + py * py;
            if (d < f1)
            {
                f2 = f1;
                f1 = d;
                id = h;
            }
            else if (d < f2) f2 = d;
        }
        return new VoronoiCell(MathF.Sqrt(f1), MathF.Sqrt(f2), id);
    }

    public static float Fbm(float x, float y, int octaves = 5, float gain = 0.5f, int seed = 0, int periodX = 0, int periodY = 0)
    {
        float sum = 0, amplitude = 1, total = 0;
        for (int o = 0; o < octaves; o++)
        {
            sum += Perlin(x, y, unchecked(seed + o * 1013), periodX, periodY) * amplitude;
            total += amplitude;
            amplitude *= gain;
            x *= 2;
            y *= 2;
            periodX *= 2;
            periodY *= 2;
        }
        return total > 0 ? sum / total : 0;
    }
}
