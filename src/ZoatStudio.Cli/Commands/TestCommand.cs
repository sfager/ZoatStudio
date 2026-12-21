using System.CommandLine;
using System.Text.Json;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Projects;
using ZoatStudio.Engines;
using ZoatStudio.Pipeline;

namespace ZoatStudio.Cli.Commands;

/// <summary>zoatstudio test &lt;project&gt; generates each mapping, runs its test cases, and exits non-zero if any case fails.</summary>
internal static class TestCommand
{
    public static Command Create()
    {
        var project = new Argument<string>("project") { Description = "The project folder, or its *.zoatstudio.json file." };
        var includeSuggested = new Option<bool>("--include-suggested") { Description = "Also generate rules that are only suggested." };
        var timeout = new Option<int>("--timeout") { Description = "Seconds allowed for each test case.", DefaultValueFactory = _ => 30 };

        var command = new Command("test", "Generate each mapping, run its test cases, check the output, and report.") { project, includeSuggested, timeout };
        command.SetAction(async (parse, cancellationToken) =>
            await RunAsync(parse.GetValue(project)!, parse.GetValue(includeSuggested), TimeSpan.FromSeconds(parse.GetValue(timeout)), Console.Out, Console.Error, cancellationToken));
        return command;
    }

    internal static async Task<int> RunAsync(string path, bool includeSuggested, TimeSpan timeout, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var (_, project, exit) = await CliProject.OpenAsync(path, error, cancellationToken);
        if (project is null)
        {
            return exit;
        }

        var registry = EngineRegistry.CreateDefault();
        var failures = 0;
        foreach (var mapping in project.Mappings)
        {
            var run = await ProjectPipeline.TestMappingAsync(project, mapping, includeSuggested, timeout, registry, cancellationToken);
            foreach (var diagnostic in run.Run.Diagnostics)
            {
                error.WriteLine(DiagnosticFormat.Format(diagnostic));
            }
            if (run.Run.Generation?.Xslt is null)
            {
                failures++;
                continue;
            }
            if (run.EngineProblem is { } problem)
            {
                error.WriteLine(DiagnosticFormat.Format(problem));
                failures++;
                continue;
            }
            if (run.NoTestCases)
            {
                output.WriteLine($"{run.MappingId}: no test cases found under tests/{run.MappingId}/");
                continue;
            }

            var result = run.Result!;
            foreach (var diagnostic in result.CompileDiagnostics)
            {
                error.WriteLine(DiagnosticFormat.Format(diagnostic));
            }
            if (result.CompileDiagnostics.Any(d => d.Severity == Severity.Error))
            {
                failures++;
                continue;
            }
            foreach (var testCase in result.Cases)
            {
                output.WriteLine($"{(testCase.Passed ? "PASS" : "FAIL")} {run.MappingId}/{testCase.Name} ({testCase.Duration.TotalMilliseconds:0} ms)");
                foreach (var message in testCase.Messages)
                {
                    output.WriteLine($"  xsl:message: {message}");
                }
                foreach (var diagnostic in testCase.Diagnostics)
                {
                    error.WriteLine("  " + DiagnosticFormat.Format(diagnostic));
                }
                if (!testCase.Passed)
                {
                    failures++;
                }
            }
        }

        output.WriteLine(failures == 0 ? "All tests passed." : $"{failures} failure(s).");
        return failures == 0 ? 0 : 1;
    }
}
