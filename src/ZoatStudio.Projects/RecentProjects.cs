using System.Text.Json;
using System.Text.Json.Nodes;
using ZoatStudio.Core.Settings;

namespace ZoatStudio.Projects;

/// <summary>The recently opened project folders, newest first, kept in the "recentProjects" section of settings.json.</summary>
public sealed class RecentProjects(string settingsPath)
{
    public const string Section = "recentProjects";
    public const int Limit = 10;

    public IReadOnlyList<string> Get()
    {
        try
        {
            return UserSettingsFile.Read(settingsPath)[Section] is JsonArray items
                ? items.Select(i => i?.GetValue<string>()).OfType<string>().Where(p => p.Length > 0).Take(Limit).ToList()
                : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException or FormatException)
        {
            return [];   // a damaged settings file must not stop a project from opening
        }
    }

    /// <summary>Moves a folder to the top of the list. Failing to write the list is not an error for the caller.</summary>
    public void Add(string folder)
    {
        try
        {
            var full = Path.GetFullPath(folder);
            var list = Get().Where(p => !string.Equals(p, full, StringComparison.Ordinal)).Prepend(full).Take(Limit);
            UserSettingsFile.WriteSection(settingsPath, Section, new JsonArray(list.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray()));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // The list is a convenience.
        }
    }
}
