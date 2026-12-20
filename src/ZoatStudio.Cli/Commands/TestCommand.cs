using System.CommandLine;
using System.Text.Json;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Projects;
using ZoatStudio.Engines;
using ZoatStudio.Projects;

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
        var (_, project, exit) = await ProjectPipeline.OpenAsync(path, error, cancellationToken);
        if (project is null)
        {
            return exit;
        }

        var registry = EngineRegistry.CreateDefault();
        var failures = 0;
        foreach (var mapping in project.Mappings)
        {
            var run = ProjectPipeline.Generate(project, mapping, includeSuggested);
            foreach (var diagnostic in run.Diagnostics)
            {
                error.WriteLine(DiagnosticFormat.Format(diagnostic));
            }
            if (run.Generation?.Xslt is null)
            {
                failures++;
                continue;
            }

            var version = mapping.Definition.Output.XsltVersion;
            project.Manifest.Engines.TryGetValue(version == Core.Mapping.XsltVersion.V1_0 ? "1.0" : "2.0", out var preferred);
            var (engine, problem) = registry.Resolve(version, preferred);
            if (engine is null)
            {
                error.WriteLine(DiagnosticFormat.Format(problem!));
                failures++;
                continue;
            }

            var cases = ProjectStore.FindTestCases(project, mapping.Definition.Id);
            if (cases.Count == 0)
            {
                output.WriteLine($"{mapping.Definition.Id}: no test cases found under tests/{mapping.Definition.Id}/");
                continue;
            }

            var targetXsd = LoadTargetSchema(project, mapping, out var xsdFolder);
            var testCases = cases.Select(c => ToTestCase(c)).ToList();
            var result = await new TestRunner(engine).RunAsync(run.Generation, testCases, new TestRunOptions(targetXsd, xsdFolder, timeout), cancellationToken);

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
                output.WriteLine($"{(testCase.Passed ? "PASS" : "FAIL")} {mapping.Definition.Id}/{testCase.Name} ({testCase.Duration.TotalMilliseconds:0} ms)");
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

    private static XsltTestCase ToTestCase(ProjectTestCase file) =>
        new(file.Name, File.ReadAllText(file.InputPath), file.ExpectedPath is null ? null : File.ReadAllText(file.ExpectedPath),
            file.ParametersPath is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file.ParametersPath)));

    private static string? LoadTargetSchema(ZoatStudioProject project, LoadedMapping mapping, out string? folder)
    {
        folder = null;
        if (mapping.Definition.Target.SchemaRef is not { } relative || !ProjectPaths.TryResolve(project.Folder, relative, out var full) || !File.Exists(full))
        {
            return null;
        }
        folder = Path.GetDirectoryName(full);
        return File.ReadAllText(full);
    }
}
