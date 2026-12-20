using System.CommandLine;
using ZoatStudio.Core.Diagnostics;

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
        var (store, project, exit) = await ProjectPipeline.OpenAsync(path, error, cancellationToken);
        if (project is null)
        {
            return exit;
        }

        var failed = false;
        foreach (var mapping in project.Mappings)
        {
            var run = ProjectPipeline.Generate(project, mapping, includeSuggested);
            foreach (var diagnostic in run.Diagnostics)
            {
                error.WriteLine(DiagnosticFormat.Format(diagnostic));
            }
            if (run.Generation?.Xslt is not { } xslt)
            {
                failed = true;
                continue;
            }
            var written = await store.WriteGeneratedAsync(project, mapping.Definition.Id, xslt, cancellationToken);
            output.WriteLine($"{mapping.Definition.Id}: wrote {ZoatStudio.Projects.ProjectPaths.ToRelative(project.Folder, written)}");
            failed |= run.Diagnostics.Any(d => d.Severity == Severity.Error);
        }
        return failed ? 1 : 0;
    }
}
