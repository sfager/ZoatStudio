using System.Diagnostics;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Xml;

namespace ZoatStudio.Engines;

public sealed record XsltTestCase(string Name, string InputXml, string? ExpectedXml = null, IReadOnlyDictionary<string, string>? Parameters = null);

public sealed record XsltTestCaseResult(
    string Name, bool Passed, string? Output, IReadOnlyList<string> Messages, IReadOnlyList<Diagnostic> Diagnostics, TimeSpan Duration);

public sealed record XsltTestRun(IReadOnlyList<Diagnostic> CompileDiagnostics, IReadOnlyList<XsltTestCaseResult> Cases)
{
    public bool Passed => CompileDiagnostics.All(d => d.Severity != Severity.Error) && Cases.All(c => c.Passed);
}

public sealed record TestRunOptions(string? TargetXsd = null, string? TargetXsdFolder = null, TimeSpan? Timeout = null)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Runs pipeline stages 2 to 5 for a generated stylesheet: compile, run each case, validate against the target XSD,
/// and compare with the expected output. Engine problems are mapped back to rules through the rule-to-line map.
/// </summary>
public sealed class TestRunner(IXsltEngine engine)
{
    public async Task<XsltTestRun> RunAsync(
        GenerationResult generation, IReadOnlyList<XsltTestCase> cases, TestRunOptions options, CancellationToken cancellationToken)
    {
        if (generation.Xslt is null)
        {
            return new XsltTestRun(generation.Diagnostics.Where(d => d.Severity == Severity.Error).ToList(), []);
        }

        var compile = await engine.CompileAsync(generation.Xslt, cancellationToken).ConfigureAwait(false);
        if (!compile.Succeeded || compile.Stylesheet is null)
        {
            return new XsltTestRun(compile.Diagnostics.Select(d => WithRule(d, generation)).ToList(), []);
        }

        var results = new List<XsltTestCaseResult>();
        foreach (var testCase in cases)
        {
            results.Add(await RunCaseAsync(compile.Stylesheet, generation, testCase, options, cancellationToken).ConfigureAwait(false));
        }
        return new XsltTestRun(compile.Diagnostics, results);
    }

    private async Task<XsltTestCaseResult> RunCaseAsync(
        ICompiledStylesheet stylesheet, GenerationResult generation, XsltTestCase testCase, TestRunOptions options, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Timeout ?? TestRunOptions.DefaultTimeout);

        TransformResult transform;
        try
        {
            using var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(testCase.InputXml));
            transform = await engine.TransformAsync(stylesheet, input, testCase.Parameters ?? new Dictionary<string, string>(), timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new XsltTestCaseResult(testCase.Name, false, null, [],
                [new Diagnostic(Severity.Error, EngineDiagnosticCodes.Timeout,
                    $"Test case '{testCase.Name}' did not finish within {(options.Timeout ?? TestRunOptions.DefaultTimeout).TotalSeconds:0.##} seconds.")],
                stopwatch.Elapsed);
        }

        var diagnostics = transform.Diagnostics.Select(d => WithRule(d, generation)).ToList();
        if (!transform.Succeeded || transform.Output is null)
        {
            return new XsltTestCaseResult(testCase.Name, false, null, transform.Messages, diagnostics, stopwatch.Elapsed);
        }

        if (options.TargetXsd is not null)
        {
            diagnostics.AddRange(new OutputSchemaValidator().Validate(transform.Output, options.TargetXsd, options.TargetXsdFolder));
        }
        if (testCase.ExpectedXml is not null)
        {
            diagnostics.AddRange(CompareWithExpected(transform.Output, testCase.ExpectedXml));
        }

        var passed = diagnostics.All(d => d.Severity != Severity.Error);
        return new XsltTestCaseResult(testCase.Name, passed, transform.Output, transform.Messages, diagnostics, stopwatch.Elapsed);
    }

    private static IEnumerable<Diagnostic> CompareWithExpected(string output, string expected)
    {
        System.Xml.Linq.XDocument expectedDocument, actualDocument;
        try
        {
            expectedDocument = XmlDiff.Parse(expected);
        }
        catch (System.Xml.XmlException ex)
        {
            return [new Diagnostic(Severity.Error, EngineDiagnosticCodes.ExpectedNotReadable, "The expected output is not readable XML: " + ex.Message)];
        }
        try
        {
            actualDocument = XmlDiff.Parse(output);
        }
        catch (System.Xml.XmlException ex)
        {
            return [new Diagnostic(Severity.Error, EngineDiagnosticCodes.OutputNotXml, "The output is not well-formed XML: " + ex.Message)];
        }
        return XmlDiff.Compare(expectedDocument, actualDocument)
            .Select(d => new Diagnostic(Severity.Error, EngineDiagnosticCodes.OutputDiffers, $"{d.Path}: {d.Message}", new DiagnosticLocation(Path: d.Path)));
    }

    /// <summary>Adds the rule whose generated lines contain the diagnostic's line; the smallest enclosing range wins.</summary>
    private static Diagnostic WithRule(Diagnostic diagnostic, GenerationResult generation)
    {
        if (diagnostic.Location?.Line is not { } line)
        {
            return diagnostic;
        }
        var owner = generation.RuleLines.Where(r => r.Value.Contains(line)).OrderBy(r => r.Value.Length).ThenBy(r => r.Key, StringComparer.Ordinal).FirstOrDefault();
        return owner.Key is null ? diagnostic : diagnostic with { Location = diagnostic.Location with { RuleId = owner.Key } };
    }
}
