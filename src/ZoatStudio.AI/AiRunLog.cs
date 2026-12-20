using System.Text.Json;

namespace ZoatStudio.AI;

public sealed record AiLogMessage(string Role, string Text);

/// <summary>One AI run as it is logged: the prompt version, every message sent and received, and the diagnostics. Never a key.</summary>
public sealed record AiRunRecord(string PromptVersion, DateTimeOffset StartedAt, List<AiLogMessage> Messages)
{
    public List<string> Diagnostics { get; init; } = [];
}

public interface IAiRunLog
{
    Task WriteAsync(AiRunRecord run, CancellationToken cancellationToken);
}

/// <summary>Writes each run as a JSON file under a folder such as .zoatstudio/ai-log/.</summary>
public sealed class FolderAiRunLog(string folder) : IAiRunLog
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public async Task WriteAsync(AiRunRecord run, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(folder);
        var name = $"{run.StartedAt:yyyyMMdd-HHmmss-fff}-{run.PromptVersion}.json";
        var path = Path.Combine(folder, name);
        var temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(run, Json) + "\n", cancellationToken).ConfigureAwait(false);
        File.Move(temporary, path, overwrite: true);
    }
}
