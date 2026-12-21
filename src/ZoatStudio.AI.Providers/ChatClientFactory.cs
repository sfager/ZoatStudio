using System.ClientModel;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;
using ZoatStudio.AI;

namespace ZoatStudio.AI.Providers;

/// <summary>Builds an <see cref="IChatClient"/> for a provider profile. API keys come from environment variables only.</summary>
public static class ChatClientFactory
{
    /// <returns>The client, or null with a message the user can act on (unknown provider, missing key, bad endpoint).</returns>
    public static IChatClient? Create(AiProviderProfile profile, out string? problem)
    {
        problem = null;
        switch (profile.Provider.ToLowerInvariant())
        {
            case AiProviderProfile.Ollama:
                if (!Uri.TryCreate(profile.Endpoint ?? "http://localhost:11434", UriKind.Absolute, out var ollamaEndpoint))
                {
                    problem = $"The Ollama endpoint '{profile.Endpoint}' is not a valid URL.";
                    return null;
                }
                var httpClient = new HttpClient
                {
                    BaseAddress = ollamaEndpoint,
                    Timeout = TimeSpan.FromMinutes(10)
                };
                return new OllamaApiClient(httpClient, profile.Model);

            case AiProviderProfile.OpenAi:
                var key = profile.ApiKeyVariable is { Length: > 0 } variable ? Environment.GetEnvironmentVariable(variable) : null;
                if (string.IsNullOrWhiteSpace(key))
                {
                    problem = $"No API key: set the environment variable {profile.ApiKeyVariable ?? "ZOATSTUDIO_OPENAI_KEY"}.";
                    return null;
                }
                var options = new OpenAIClientOptions();
                if (profile.Endpoint is { Length: > 0 } endpoint)
                {
                    if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
                    {
                        problem = $"The OpenAI endpoint '{endpoint}' is not a valid URL.";
                        return null;
                    }
                    options.Endpoint = uri;
                }
                return new OpenAIClient(new ApiKeyCredential(key), options).GetChatClient(profile.Model).AsIChatClient();

            default:
                problem = $"Unknown provider '{profile.Provider}'. Supported: ollama, openai.";
                return null;
        }
    }
}
