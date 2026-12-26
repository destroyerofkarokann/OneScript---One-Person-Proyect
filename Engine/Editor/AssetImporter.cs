using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using OneScript.Core;
using OneScript.Graphics;
using Raylib_cs;

namespace OneScript.Editor;

public sealed class AssetImporter
{
    static readonly string[] Companions = { ".bin", ".png", ".jpg", ".jpeg", ".mtl", ".tga", ".bmp" };

    readonly ProjectPaths _paths;
    readonly ConcurrentQueue<string[]> _picked = new();
    volatile bool _open;

    public AssetImporter(ProjectPaths paths) => _paths = paths;

    public bool DialogOpen => _open;

    static bool Is(string path, string[] extensions) => extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public string FolderFor(string file) =>
        Is(file, AssetCache.ModelExtensions) ? _paths.Models :
        Is(file, AssetCache.TextureExtensions) ? _paths.Textures :
        Is(file, AssetCache.SoundExtensions) ? _paths.Audio :
        throw new ArgumentException($"{Path.GetFileName(file)}: formato no soportado (usa .glb, .gltf, .obj, .png, .jpg, .wav, .ogg o .mp3)");

    public string Import(string file)
    {
        file = Path.GetFullPath(file);
        string folder = FolderFor(file);
        if (!File.Exists(file)) throw new FileNotFoundException($"No existe {file}");
        if (file.StartsWith(_paths.Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return _paths.Relative(file);

        string name = ProjectPaths.SafeName(Path.GetFileNameWithoutExtension(file));
        string ext = Path.GetExtension(file).ToLowerInvariant();
        var parts = Dependencies(file);
        string target;
        if (parts.Count == 0) target = CopyUnique(file, folder, name, ext);
        else
        {
            string source = Path.GetDirectoryName(file)!;
            string home = Path.Combine(folder, name);
            for (int i = 1; Directory.Exists(home) && !SameSet(home, name + ext, file, source, parts); i++) home = Path.Combine(folder, $"{name}_{i}");
            Directory.CreateDirectory(home);
            foreach (var part in parts)
            {
                string to = Path.Combine(home, part);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(Path.Combine(source, part), to, true);
            }
            target = Path.Combine(home, name + ext);
            File.Copy(file, target, true);
        }
        string rel = _paths.Relative(target);
        Log.Info($"Importado: {rel}" + (parts.Count > 0 ? $" (+{parts.Count} archivos)" : ""));
        return rel;
    }

    static bool SameSet(string home, string main, string file, string source, List<string> parts) =>
        SameFile(Path.Combine(home, main), file) && parts.All(p => SameFile(Path.Combine(home, p), Path.Combine(source, p)));

    static bool SameFile(string a, string b)
    {
        if (!File.Exists(a) || new FileInfo(a).Length != new FileInfo(b).Length) return false;
        return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }

    static string CopyUnique(string file, string folder, string name, string ext)
    {
        string target = Path.Combine(folder, name + ext);
        for (int i = 1; File.Exists(target); i++)
        {
            if (SameFile(target, file)) return target;
            target = Path.Combine(folder, $"{name}_{i}{ext}");
        }
        Directory.CreateDirectory(folder);
        File.Copy(file, target);
        return target;
    }

    static List<string> Dependencies(string file)
    {
        string root = Path.GetDirectoryName(file)!;
        var found = new List<string>();

        void Add(string relative, string? from = null)
        {
            relative = relative.Trim().Trim('"').Replace('/', Path.DirectorySeparatorChar);
            if (relative.Length == 0 || Path.IsPathRooted(relative)) return;
            string full = Path.GetFullPath(Path.Combine(from ?? root, relative));
            bool inside = full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (!inside || !Is(full, Companions) || !File.Exists(full))
            {
                Log.Warn($"{Path.GetFileName(file)}: no se importo la dependencia '{relative}'");
                return;
            }
            string rel = Path.GetRelativePath(root, full);
            if (!found.Contains(rel, StringComparer.OrdinalIgnoreCase)) found.Add(rel);
        }

        switch (Path.GetExtension(file).ToLowerInvariant())
        {
            case ".gltf":
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                foreach (var group in new[] { "buffers", "images" })
                {
                    if (!doc.RootElement.Has(group, out var list) || list.ValueKind != JsonValueKind.Array) continue;
                    foreach (var item in list.EnumerateArray())
                        if (item.Str("uri") is { Length: > 0 } uri && !uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) Add(Uri.UnescapeDataString(uri));
                }
                break;
            }
            case ".obj":
            {
                foreach (var line in File.ReadLines(file))
                    if (line.StartsWith("mtllib ", StringComparison.Ordinal)) Add(line[7..]);
                foreach (var mtl in found.Where(f => f.EndsWith(".mtl", StringComparison.OrdinalIgnoreCase)).ToArray())
                {
                    string full = Path.Combine(root, mtl);
                    foreach (var raw in File.ReadLines(full))
                    {
                        var words = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (words.Length < 2 || !(words[0].StartsWith("map_", StringComparison.OrdinalIgnoreCase) || words[0].Equals("bump", StringComparison.OrdinalIgnoreCase))) continue;
                        Add(words[1].StartsWith('-') ? words[^1] : string.Join(' ', words[1..]), Path.GetDirectoryName(full));
                    }
                }
                break;
            }
        }
        return found;
    }

    public List<string> ImportAll(IEnumerable<string> files)
    {
        var done = new List<string>();
        foreach (var f in files)
        {
            try { done.Add(Import(f)); }
            catch (Exception ex) { Log.Exception("Importar", ex); }
        }
        return done;
    }

    public List<string>? Poll()
    {
        if (Raylib.IsFileDropped()) return ImportAll(Raylib.GetDroppedFiles());
        return _picked.TryDequeue(out var files) ? ImportAll(files) : null;
    }

    public void OpenDialog()
    {
        if (_open) return;
        if (!OperatingSystem.IsWindows())
        {
            Log.Warn("El dialogo nativo solo existe en Windows: arrastra los archivos a la ventana");
            return;
        }
        _open = true;
        var thread = new Thread(() =>
        {
            try
            {
                if (OperatingSystem.IsWindows() && ShowDialog() is { Length: > 0 } files) _picked.Enqueue(files);
            }
            catch (Exception ex) { Log.Exception("Dialogo de importacion", ex); }
            finally { _open = false; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OpenFileName
    {
        public int Size;
        public nint Owner, Instance;
        public string Filter;
        public nint CustomFilter;
        public int MaxCustomFilter, FilterIndex;
        public nint File;
        public int MaxFile;
        public nint FileTitle;
        public int MaxFileTitle;
        public string? InitialDir;
        public string Title;
        public int Flags;
        public short FileOffset, FileExtension;
        public string? DefaultExtension;
        public nint CustomData, Hook;
        public string? Template;
        public nint Reserved;
        public int ReservedInt, FlagsEx;
    }

    [SupportedOSPlatform("windows")]
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetOpenFileNameW")]
    static extern bool GetOpenFileName(ref OpenFileName data);

    [SupportedOSPlatform("windows")]
    [DllImport("comdlg32.dll")]
    static extern int CommDlgExtendedError();

    [SupportedOSPlatform("windows")]
    static string[]? ShowDialog()
    {
        const int Explorer = 0x80000, MultiSelect = 0x200, FileMustExist = 0x1000, NoChangeDir = 0x8, HideReadOnly = 0x4;
        const int Chars = 32768;
        nint buffer = Marshal.AllocHGlobal(Chars * 2);
        try
        {
            Marshal.WriteInt32(buffer, 0);
            var data = new OpenFileName
            {
                Size = Marshal.SizeOf<OpenFileName>(),
                Filter = "Assets\0*.glb;*.gltf;*.obj;*.png;*.jpg;*.jpeg;*.wav;*.ogg;*.mp3\0Modelos\0*.glb;*.gltf;*.obj\0Texturas\0*.png;*.jpg;*.jpeg\0Audio\0*.wav;*.ogg;*.mp3\0",
                FilterIndex = 1,
                File = buffer,
                MaxFile = Chars,
                Title = "Importar asset",
                Flags = Explorer | MultiSelect | FileMustExist | NoChangeDir | HideReadOnly
            };
            if (!GetOpenFileName(ref data))
            {
                int code = CommDlgExtendedError();
                if (code != 0) Log.Error($"El dialogo de Windows fallo (codigo 0x{code:X})");
                return null;
            }
            var names = Marshal.PtrToStringUni(buffer, Chars).Split('\0').TakeWhile(s => s.Length > 0).ToArray();
            return names.Length <= 1 ? names : names.Skip(1).Select(n => Path.Combine(names[0], n)).ToArray();
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
