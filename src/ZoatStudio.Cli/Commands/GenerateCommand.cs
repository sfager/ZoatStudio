using System.CommandLine;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Pipeline;

namespace ZoatStudio.Cli.Commands;

/// <summary>zoatstudio generate &lt;project&gt; writes generated/&lt;mapping id&gt;.xslt for every mapping.</summary>
internal static class GenerateCommand
{
    public static Command Create()
    {
        var project = new Argument<string>("project") { Description = "The project folder, or its *.zoatstudio.json file." };
        var includeSuggested = new Option<bool>("--include-suggested") { Description = "Also generate rules that are only suggested (adds warning ZS3005 for each)." };

        var command = new Command("generate", "Validate each mapping in a project and write its XSLT to generated/.") { project, includeSuggested };
        command.SetAction(async (parse, cancellationToken) =>
            await RunAsync(parse.GetValue(project)!, parse.GetValue(includeSuggested), Console.Out, Console.Error, cancellationToken));
        return command;
    }

    internal static async Task<int> RunAsync(string path, bool includeSuggested, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var (store, project, exit) = await CliProject.OpenAsync(path, error, cancellationToken);
        if (project is null)
        {
            return exit;
        }

        var failed = false;
        foreach (var mapping in project.Mappings)
        {
            var generation = await ProjectPipeline.GenerateAndWriteAsync(store, project, mapping, includeSuggested, cancellationToken);
            var ejectedPath = ProjectPipeline.EjectedPath(project, mapping.Definition.Id);
            foreach (var diagnostic in generation.Run.Diagnostics.Where(d => ejectedPath is null || d.Severity == Severity.Error))
            {
                error.WriteLine(DiagnosticFormat.Format(diagnostic));
            }
            if (ejectedPath is not null)
            {
                output.WriteLine($"{mapping.Definition.Id}: ejected, kept {ejectedPath} (not regenerated)");
                failed |= generation.Run.Diagnostics.Any(d => d.Severity == Severity.Error);
                continue;
            }
            if (generation.WrittenPath is not { } written)
            {
                failed = true;
                continue;
            }
            output.WriteLine($"{mapping.Definition.Id}: wrote {ZoatStudio.Projects.ProjectPaths.ToRelative(project.Folder, written)}");
            failed |= generation.Run.Diagnostics.Any(d => d.Severity == Severity.Error);
        }
        return failed ? 1 : 0;
    }
}
