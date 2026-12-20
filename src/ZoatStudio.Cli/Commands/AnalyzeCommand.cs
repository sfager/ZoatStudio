using System.CommandLine;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Schema;
using ZoatStudio.Schema;

namespace ZoatStudio.Cli.Commands;

/// <summary>zoatstudio analyze &lt;file.xsd|file.xml&gt;... prints the schema outline.</summary>
internal static class AnalyzeCommand
{
    public static Command Create()
    {
        var files = new Argument<string[]>("files") { Description = "XSD files (.xsd) and sample XML files (.xml).", Arity = ArgumentArity.OneOrMore };
        var root = new Option<string?>("--root") { Description = "Name of the root element when the XSD declares several." };
        var noSamples = new Option<bool>("--no-sample-values") { Description = "Leave sample values out of the outline." };

        var command = new Command("analyze", "Analyze XSD and sample XML files and print the outline.") { files, root, noSamples };
        command.SetAction(parse => Run(
            parse.GetValue(files) ?? [], parse.GetValue(root), parse.GetValue(noSamples), Console.Out, Console.Error));
        return command;
    }

    internal static int Run(string[] paths, string? root, bool noSampleValues, TextWriter output, TextWriter error)
    {
        var schemaFiles = new List<SchemaSource>();
        var samples = new List<SchemaSource>();
        foreach (var path in paths)
        {
            if (!File.Exists(path))
            {
                error.WriteLine($"error ZS1001: file not found: {path}");
                return 1;
            }
            var full = Path.GetFullPath(path);
            var source = new SchemaSource(Path.GetFileName(full), File.ReadAllText(full), Path.GetDirectoryName(full));
            if (string.Equals(Path.GetExtension(path), ".xsd", StringComparison.OrdinalIgnoreCase))
            {
                schemaFiles.Add(source);
            }
            else
            {
                samples.Add(source with { BaseDirectory = null });
            }
        }

        var result = new SchemaAnalyzer().Analyze(new SchemaInput(schemaFiles, samples, root));
        foreach (var diagnostic in result.Diagnostics)
        {
            error.WriteLine(Format(diagnostic));
        }
        if (result.Model is null || result.HasErrors)
        {
            return 1;
        }
        output.Write(SchemaOutlineWriter.Write(result.Model, includeSampleValues: !noSampleValues));
        return 0;
    }

    private static string Format(Diagnostic diagnostic)
    {
        var where = diagnostic.Location switch
        {
            { File: { } file, Line: { } line } => $"{file}({line}): ",
            { File: { } file } => $"{file}: ",
            { Path: { } path } => $"{path}: ",
            _ => "",
        };
        return $"{where}{diagnostic.Severity.ToString().ToLowerInvariant()} {diagnostic.Code}: {diagnostic.Message}";
    }
}
