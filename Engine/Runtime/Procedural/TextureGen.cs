using System.Numerics;
using System.Text;
using OneScript.Core;
using Raylib_cs;

namespace OneScript.Procedural;

public sealed record TextureSpec(string Preset)
{
    public const string Prefix = "gen:";

    public int Size { get; init; } = 256;
    public int Seed { get; init; } = 1;
    public int Scale { get; init; } = 1;
    public Color? ColorA { get; init; }
    public Color? ColorB { get; init; }
    public float Normal { get; init; }

    public static bool IsSpec(string text) => text.TrimStart().StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    public static TextureSpec Parse(string text)
    {
        var t = new SpecText(text, Prefix);
        return new TextureSpec(t.Head)
        {
            Size = t.Int("size", 256),
            Seed = t.Int("seed", 1),
            Scale = t.Int("scale", 1),
            ColorA = t.Text("a") is { } a ? JsonUtil.ParseColor(a, "a") : null,
            ColorB = t.Text("b") is { } b ? JsonUtil.ParseColor(b, "b") : null,
            Normal = t.Num("normal", 0)
        }.Validated();
    }

    public TextureSpec Validated()
    {
        if (Array.IndexOf(TextureGen.Presets, Preset) < 0) throw new ArgumentException($"Preset de textura desconocido '{Preset}' (hay: {string.Join(", ", TextureGen.Presets)})");
        if (Size is < 16 or > 2048) throw new ArgumentException("size debe estar entre 16 y 2048");
        if (Scale is < 1 or > 16) throw new ArgumentException("scale debe estar entre 1 y 16");
        if (Normal is < 0 or > 20) throw new ArgumentException("normal debe estar entre 0 y 20");
        return this;
    }

    public override string ToString()
    {
        var sb = new StringBuilder(Prefix).Append(Preset);
        SpecText.Append(sb, "size", Size, 256);
        SpecText.Append(sb, "seed", Seed.ToString());
        SpecText.Append(sb, "scale", Scale, 1);
        SpecText.Append(sb, "a", ColorA is { } a ? JsonUtil.ToHex(a) : null);
        SpecText.Append(sb, "b", ColorB is { } b ? JsonUtil.ToHex(b) : null);
        SpecText.Append(sb, "normal", Normal, 0);
        return sb.ToString();
    }
}

public sealed class TextureMap
{
    public required int Size { get; init; }
    public required float[] Heights { get; init; }
    public required Color[] Pixels { get; init; }
}

public static class TextureGen
{
    public static readonly string[] Presets = { "rock", "wood", "marble", "clouds", "water_caustics", "bricks", "grass_stylized" };

    static (Color A, Color B) Palette(string preset) => preset switch
    {
        "rock" => (new Color(74, 72, 78, 255), new Color(168, 164, 160, 255)),
        "wood" => (new Color(104, 62, 34, 255), new Color(196, 138, 84, 255)),
        "marble" => (new Color(112, 116, 134, 255), new Color(240, 238, 234, 255)),
        "clouds" => (new Color(92, 156, 224, 255), new Color(255, 255, 255, 255)),
        "water_caustics" => (new Color(22, 104, 168, 255), new Color(196, 246, 255, 255)),
        "bricks" => (new Color(150, 66, 48, 255), new Color(196, 188, 176, 255)),
        _ => (new Color(56, 124, 52, 255), new Color(150, 206, 88, 255))
    };

    public static TextureMap Generate(TextureSpec spec)
    {
        spec.Validated();
        int n = spec.Size;
        var heights = new float[n * n];
        var pixels = new Color[n * n];
        var (defaultA, defaultB) = Palette(spec.Preset);
        var a = Rgb(spec.ColorA ?? defaultA);
        var b = Rgb(spec.ColorB ?? defaultB);
        Parallel.For(0, n, y =>
        {
            for (int x = 0; x < n; x++)
            {
                float height = Sample(spec, (float)x / n, (float)y / n, out float mix, out float shade);
                heights[y * n + x] = Math.Clamp(height, 0f, 1f);
                pixels[y * n + x] = Pack(Vector3.Lerp(a, b, Math.Clamp(mix, 0f, 1f)) * shade);
            }
        });
        return new TextureMap { Size = n, Heights = heights, Pixels = spec.Normal > 0 ? NormalMap(heights, n, n, spec.Normal) : pixels };
    }

    static float Sample(TextureSpec s, float u, float v, out float mix, out float shade)
    {
        int k = s.Scale, seed = s.Seed;
        shade = 1f;
        switch (s.Preset)
        {
            case "rock":
            {
                float n = Fbm(u, v, 4 * k, 4 * k, 5, seed) * 0.5f + 0.5f;
                var cell = Cell(u + Fbm(u, v, 6 * k, 6 * k, 3, seed + 5) * 0.03f / k, v, 5 * k, 5 * k, seed + 9);
                float crack = Noise.Smooth(0f, 0.09f, cell.Edge);
                float h = (0.3f + n * 0.7f) * (0.45f + 0.55f * crack);
                mix = h + (Noise.Unit(cell.Id) - 0.5f) * 0.18f;
                return h;
            }
            case "wood":
            {
                float warp = Fbm(u, v, 3 * k, k, 3, seed) * 0.7f;
                float rings = 0.5f + 0.5f * MathF.Sin(MathF.Tau * (7 * k * u + warp * 1.6f));
                float grain = Fbm(u, v, 64 * k, 4 * k, 2, seed + 3) * 0.5f + 0.5f;
                float h = rings * 0.65f + grain * 0.35f;
                mix = h;
                return h;
            }
            case "marble":
            {
                float turbulence = Fbm(u, v, 2 * k, 2 * k, 5, seed);
                float wave = MathF.Abs(MathF.Sin(MathF.PI * (k * (u + 2 * v) + turbulence * 2.6f)));
                float h = MathF.Pow(wave, 0.36f);
                mix = h + Fbm(u, v, 16 * k, 16 * k, 2, seed + 7) * 0.05f;
                return 0.9f + h * 0.1f;
            }
            case "clouds":
            {
                float n = Fbm(u, v, 3 * k, 3 * k, 6, seed) * 0.5f + 0.5f;
                mix = Noise.Smooth(0.42f, 0.72f, n);
                return mix;
            }
            case "water_caustics":
            {
                float wx = Fbm(u, v, 4 * k, 4 * k, 2, seed) * 0.05f / k, wy = Fbm(u, v, 4 * k, 4 * k, 2, seed + 21) * 0.05f / k;
                float first = 1f - Noise.Smooth(0f, 0.32f, Cell(u + wx, v + wy, 5 * k, 5 * k, seed).Edge);
                float second = 1f - Noise.Smooth(0f, 0.28f, Cell(u - wy, v + wx, 8 * k, 8 * k, seed + 4).Edge);
                float h = first * first * 0.75f + second * second * 0.3f;
                mix = 0.08f + h * 0.92f;
                return h;
            }
            case "bricks":
            {
                int rows = 8 * k, columns = 4 * k;
                float y = v * rows;
                int row = (int)MathF.Floor(y);
                float x = u * columns + (row & 1) * 0.5f;
                int column = (int)MathF.Floor(x);
                float fx = x - column, fy = y - row;
                float edge = MathF.Min(MathF.Min(fx, 1f - fx) * 2f, MathF.Min(fy, 1f - fy));
                float brick = Noise.Smooth(0.05f, 0.11f, edge + Fbm(u, v, 24 * k, 24 * k, 2, seed) * 0.018f);
                float rough = Fbm(u, v, 20 * k, 20 * k, 4, seed + 2) * 0.5f + 0.5f;
                float tone = Noise.Unit(Noise.Hash(column % columns, row % rows, 5, seed));
                mix = 1f - brick;
                shade = brick > 0.5f ? 0.72f + tone * 0.34f + (rough - 0.5f) * 0.3f : 0.85f + rough * 0.2f;
                return brick * (0.72f + rough * 0.28f) + (1f - brick) * rough * 0.2f;
            }
            default:
            {
                float patches = Fbm(u, v, 3 * k, 3 * k, 3, seed) * 0.5f + 0.5f;
                var blade = Cell(u + Fbm(u, v, 5 * k, 5 * k, 2, seed + 8) * 0.03f / k, v, 34 * k, 11 * k, seed + 6);
                float tip = 1f - Noise.Smooth(0.05f, 0.75f, blade.F1);
                float band = patches < 0.42f ? 0.22f : patches < 0.58f ? 0.45f : 0.68f;
                mix = band + (tip - 0.4f) * 0.34f + (Noise.Unit(blade.Id) - 0.5f) * 0.14f;
                return tip * 0.7f + patches * 0.3f;
            }
        }
    }

    static float Fbm(float u, float v, int cellsX, int cellsY, int octaves, int seed) =>
        Noise.Fbm(u * cellsX, v * cellsY, octaves, 0.5f, seed, cellsX, cellsY);

    static VoronoiCell Cell(float u, float v, int cellsX, int cellsY, int seed) =>
        Noise.Voronoi(u * cellsX, v * cellsY, seed, cellsX, cellsY);

    public static Color[] NormalMap(float[] heights, int width, int height, float strength = 2f)
    {
        if (heights.Length != width * height) throw new ArgumentException("El heightmap no coincide con width x height");
        var result = new Color[heights.Length];
        float kx = strength * width / 128f, ky = strength * height / 128f;
        Parallel.For(0, height, y =>
        {
            int up = (y + height - 1) % height * width, down = (y + 1) % height * width, row = y * width;
            for (int x = 0; x < width; x++)
            {
                float dx = (heights[row + (x + 1) % width] - heights[row + (x + width - 1) % width]) * kx;
                float dy = (heights[down + x] - heights[up + x]) * ky;
                result[row + x] = Pack(Vector3.Normalize(new Vector3(-dx, dy, 1f)) * 0.5f + new Vector3(0.5f));
            }
        });
        return result;
    }

    public static unsafe Texture2D Upload(Color[] pixels, int width, int height)
    {
        fixed (Color* p = pixels)
        {
            var tex = Raylib.LoadTextureFromImage(Wrap(p, width, height));
            if (tex.Id == 0) throw new InvalidOperationException("No se pudo subir la textura a la GPU");
            Raylib.GenTextureMipmaps(ref tex);
            Raylib.SetTextureFilter(tex, TextureFilter.Trilinear);
            return tex;
        }
    }

    public static unsafe void SavePng(Color[] pixels, int width, int height, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        fixed (Color* p = pixels)
            if (!Raylib.ExportImage(Wrap(p, width, height), path)) throw new IOException($"No se pudo guardar {path}");
    }

    static unsafe Image Wrap(Color* pixels, int width, int height) =>
        new() { Data = pixels, Width = width, Height = height, Mipmaps = 1, Format = PixelFormat.UncompressedR8G8B8A8 };

    static Vector3 Rgb(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f);

    static Color Pack(Vector3 c)
    {
        c = Vector3.Clamp(c, Vector3.Zero, Vector3.One) * 255f + new Vector3(0.5f);
        return new Color((byte)c.X, (byte)c.Y, (byte)c.Z, (byte)255);
    }
}
