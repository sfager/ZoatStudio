using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZoatStudio.Core.Settings;

/// <summary>
/// The user's settings.json, one JSON object with a section per area ("ai", "recentProjects", ...). Each area reads and writes
/// only its own section; sections it does not know are left exactly as they are, so a new section never breaks an older reader.
/// </summary>
public static class UserSettingsFile
{
    public const string PathVariable = "ZOATSTUDIO_SETTINGS";

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true, IndentSize = 2, NewLine = "\n" };

    /// <summary>The environment override, else settings.json in the user's application data folder.</summary>
    public static string DefaultPath() =>
        Environment.GetEnvironmentVariable(PathVariable) is { Length: > 0 } overridden
            ? overridden
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZoatStudio", "settings.json");

    /// <summary>The whole file as an object. A missing file is an empty object; text that is not a JSON object throws <see cref="JsonException"/>.</summary>
    public static JsonObject Read(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }
        var node = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        return node as JsonObject ?? throw new JsonException("settings.json must contain a JSON object.");
    }

    /// <summary>Replaces one section and keeps the rest. Written atomically (temporary file, then move).</summary>
    public static void WriteSection(string path, string name, JsonNode? value)
    {
        var root = Read(path);
        root[name] = value;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, root.ToJsonString(WriteOptions) + "\n", new System.Text.UTF8Encoding(false));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
