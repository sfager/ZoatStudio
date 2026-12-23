using Microsoft.Extensions.AI;
using ZoatStudio.AI;
using ZoatStudio.AI.Providers;

namespace ZoatStudio.Web.Services;

/// <summary>Creates the chat client for a profile. A seam so tests use a fake client and never reach a model.</summary>
public interface IAiClientSource
{
    IChatClient? Create(AiProviderProfile profile, out string? problem);
}

/// <summary>The real clients (Ollama, OpenAI).</summary>
public sealed class ProviderClientSource : IAiClientSource
{
    public IChatClient? Create(AiProviderProfile profile, out string? problem) => ChatClientFactory.Create(profile, out problem);
}

/// <summary>Where the app-level AI settings (providers, confidence threshold) are read from.</summary>
public sealed record AiSettingsLocation(string Path)
{
    public (AiAppSettings Settings, string? Problem) Load() => AiAppSettings.Load(Path);
}

/// <summary>What an analysis run would talk to, shown to the user before they press the button.</summary>
public static class AiProfiles
{
    /// <summary>True when nothing leaves this computer: Ollama on localhost.</summary>
    public static bool IsLocal(AiProviderProfile profile) =>
        string.Equals(profile.Provider, AiProviderProfile.Ollama, StringComparison.OrdinalIgnoreCase)
        && (profile.Endpoint is null || Uri.TryCreate(profile.Endpoint, UriKind.Absolute, out var uri) && uri.IsLoopback);
}
