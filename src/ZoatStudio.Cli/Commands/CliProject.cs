using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Projects;
using ZoatStudio.Core.Schema;
using ZoatStudio.Generator;
using ZoatStudio.Mapping;
using ZoatStudio.Projects;
using ZoatStudio.Schema;

namespace ZoatStudio.Cli.Commands;

/// <summary>CLI-only project helpers: open a project with the validator this host chose, and print diagnostics. The pipeline itself is in ZoatStudio.Pipeline.</summary>
internal static class CliProject
{
    public static async Task<(ProjectStore Store, ZoatStudioProject? Project, int ExitCode)> OpenAsync(
        string path, TextWriter error, CancellationToken cancellationToken)
    {
        var serializer = Services.CreateSerializer(error);
        if (serializer is null)
        {
            return (null!, null, 2);
        }
        var store = new ProjectStore(serializer);
        var opened = await store.OpenAsync(path, cancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in opened.Diagnostics)
        {
            error.WriteLine(DiagnosticFormat.Format(diagnostic));
        }
        return (store, opened.Succeeded ? opened.Project : null, opened.Succeeded ? 0 : 1);
    }
}

internal static class DiagnosticFormat
{
    public static string Format(Diagnostic diagnostic)
    {
        var location = diagnostic.Location;
        var where = location switch
        {
            { File: { } file, Line: { } line } => $"{file}({line}): ",
            { File: { } file } => $"{file}: ",
            _ => "",
        };
        var rule = location?.RuleId is { } id ? $" [rule {id}]" : "";
        return $"{where}{diagnostic.Severity.ToString().ToLowerInvariant()} {diagnostic.Code}: {diagnostic.Message}{rule}";
    }
}
