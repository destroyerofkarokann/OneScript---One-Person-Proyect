namespace OneScript.Core;

public sealed class ProjectPaths
{
    public static readonly string[] Folders =
        { "Models", "Textures", "Audio", "Anims", "Scenes", "Prefabs", "Scripts", "Saves", "Previews", "Captures" };

    public string Root { get; }
    public string Models => Path.Combine(Root, "Models");
    public string Textures => Path.Combine(Root, "Textures");
    public string Audio => Path.Combine(Root, "Audio");
    public string Anims => Path.Combine(Root, "Anims");
    public string Scenes => Path.Combine(Root, "Scenes");
    public string Prefabs => Path.Combine(Root, "Prefabs");
    public string Scripts => Path.Combine(Root, "Scripts");
    public string Saves => Path.Combine(Root, "Saves");
    public string Previews => Path.Combine(Root, "Previews");
    public string Captures => Path.Combine(Root, "Captures");

    public ProjectPaths(string root) => Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);

    public ProjectPaths EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        foreach (var f in Folders) Directory.CreateDirectory(Path.Combine(Root, f));
        return this;
    }

    public string Resolve(string relative, params string[] extensions)
    {
        if (string.IsNullOrWhiteSpace(relative)) throw new ArgumentException("Ruta vacia");
        string clean = relative.Replace('\\', '/').TrimStart('/');
        if (clean.StartsWith("Project/", StringComparison.OrdinalIgnoreCase)) clean = clean["Project/".Length..];
        if (Path.IsPathRooted(clean) || clean.Contains(':')) throw new UnauthorizedAccessException("Usa rutas relativas a Project/");
        string full = Path.GetFullPath(Path.Combine(Root, clean));
        if (!full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("La ruta debe quedar dentro de Project/");
        if (extensions.Length > 0 && !extensions.Any(x => full.EndsWith(x, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Extension no permitida para '{relative}' (usa {string.Join(", ", extensions)})");
        return full;
    }

    public string Relative(string full) => Path.GetRelativePath(Root, full).Replace('\\', '/');

    public static string SafeName(string text)
    {
        var clean = new string(text.Where(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.').Take(64).ToArray()).Trim('.');
        return clean.Length > 0 ? clean : throw new ArgumentException($"Nombre no valido: '{text}'");
    }
}
