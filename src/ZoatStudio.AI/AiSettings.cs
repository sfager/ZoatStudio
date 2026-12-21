using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ZoatStudio.Core.Settings;

namespace ZoatStudio.AI;

/// <summary>
/// One AI provider profile from the user's settings.json. A profile never holds a key: <see cref="ApiKeyVariable"/> names the
/// environment variable that does.
/// </summary>
public sealed record AiProviderProfile(string Provider, string Model, string? Endpoint = null, string? ApiKeyVariable = null, string? ResponseFormat = null)
{
    public const string JsonMode = "json";
    public const string SchemaMode = "schema";

    /// <summary>
    /// How the reply is constrained: "json" (default) asks for a JSON object and leaves structure to our own checks and the
    /// repair request; "schema" also sends the proposal JSON Schema. The schema is recursive, and a local Ollama model given it
    /// returned only the root rule (first live run), so schema mode is opt-in.
    /// </summary>
    public bool UsesSchema => string.Equals(ResponseFormat, SchemaMode, StringComparison.OrdinalIgnoreCase);

    public const string Ollama = "ollama";
    public const string OpenAi = "openai";
}

/// <summary>App-level AI settings: provider profiles and the confidence threshold. Project files never contain these.</summary>
public sealed record AiAppSettings(
    string DefaultProfile,
    IReadOnlyDictionary<string, AiProviderProfile> Profiles,
    double ConfidenceThreshold = 0.7)
{
    public const string SettingsFileVariable = UserSettingsFile.PathVariable;

    /// <summary>Ollama on this machine is the default, as settled for v1. The model name is a placeholder the user can change.</summary>
    public static AiAppSettings Defaults { get; } = new(
        DefaultProfile: AiProviderProfile.Ollama,
        Profiles: new Dictionary<string, AiProviderProfile>
        {
            [AiProviderProfile.Ollama] = new(AiProviderProfile.Ollama, "llama3.1", "http://localhost:11434"),
            [AiProviderProfile.OpenAi] = new(AiProviderProfile.OpenAi, "gpt-4o-mini", null, "ZOATSTUDIO_OPENAI_KEY"),
        });

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    /// <summary>Where settings.json lives: the environment override, else the user's application data folder.</summary>
    public static string DefaultPath() => UserSettingsFile.DefaultPath();

    /// <summary>
    /// Reads settings.json, merging its profiles over the defaults. A missing file gives the defaults. Returns an error message
    /// (and the defaults) when the file cannot be parsed, so a typo never silently changes which provider is used.
    /// </summary>
    public static (AiAppSettings Settings, string? Problem) Load(string path)
    {
        if (!File.Exists(path))
        {
            return (Defaults, null);
        }
        try
        {
            // Only the "ai" section belongs to this class. Other sections (recentProjects, ...) are not ours to judge.
            var section = UserSettingsFile.Read(path)["ai"];
            var file = new SettingsFile(section?.Deserialize<AiSection>(Json));
            var profiles = new Dictionary<string, AiProviderProfile>(Defaults.Profiles, StringComparer.OrdinalIgnoreCase);
            foreach (var (name, profile) in file?.Ai?.Profiles ?? [])
            {
                profiles[name] = profile;
            }
            var settings = new AiAppSettings(
                file?.Ai?.DefaultProfile ?? Defaults.DefaultProfile,
                profiles,
                file?.Ai?.ConfidenceThreshold ?? Defaults.ConfidenceThreshold);
            return settings.Profiles.ContainsKey(settings.DefaultProfile)
                ? (settings, null)
                : (Defaults, $"settings.json: default profile '{settings.DefaultProfile}' is not defined.");
        }
        catch (JsonException ex)
        {
            return (Defaults, $"settings.json could not be read: {ex.Message}");
        }
    }

    /// <summary>Maps the project's profile name ("default" or a named profile) to a profile, or null when it is unknown.</summary>
    public AiProviderProfile? Resolve(string? profileName)
    {
        var name = string.IsNullOrWhiteSpace(profileName) || profileName == "default" ? DefaultProfile : profileName;
        return Profiles.TryGetValue(name, out var profile) ? profile : null;
    }

    private sealed record SettingsFile(AiSection? Ai);

    private sealed record AiSection(string? DefaultProfile, Dictionary<string, AiProviderProfile>? Profiles, double? ConfidenceThreshold);
}
