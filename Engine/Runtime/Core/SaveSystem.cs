using System.Text.Json;

namespace OneScript.Core;

public sealed class SaveSystem
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public SaveSystem(string directory) => Directory = directory;

    public string Directory { get; set; }

    public string PathFor(string slot) => Path.Combine(Directory, ProjectPaths.SafeName(slot) + ".json");

    public void SaveData(string slot, IDictionary<string, object?> data)
    {
        string json = JsonSerializer.Serialize(data, Options);
        SceneManager.WriteAtomic(PathFor(slot), json);
    }

    public Dictionary<string, object?>? LoadData(string slot)
    {
        string path = PathFor(slot);
        if (!File.Exists(path)) return null;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"Guardado '{slot}' corrupto");
        return (Dictionary<string, object?>)Convert(doc.RootElement)!;
    }

    public bool HasData(string slot) => File.Exists(PathFor(slot));

    public bool DeleteData(string slot)
    {
        string path = PathFor(slot);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    public string[] Slots() =>
        System.IO.Directory.Exists(Directory)
            ? System.IO.Directory.GetFiles(Directory, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)).ToArray()
            : Array.Empty<string>();

    static object? Convert(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => e.EnumerateObject().ToDictionary(p => p.Name, p => Convert(p.Value)),
        JsonValueKind.Array => e.EnumerateArray().Select(Convert).ToList(),
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.TryGetInt64(out long l) ? l : e.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };
}
