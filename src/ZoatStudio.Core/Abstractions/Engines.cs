using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Core.Abstractions;

/// <summary>A stylesheet an engine has compiled and can run many times.</summary>
public interface ICompiledStylesheet
{
}

public sealed record CompileResult(bool Succeeded, ICompiledStylesheet? Stylesheet, IReadOnlyList<Diagnostic> Diagnostics);

public sealed record TransformResult(
    bool Succeeded,
    string? Output,
    IReadOnlyList<string> Messages,
    TimeSpan Duration,
    IReadOnlyList<Diagnostic> Diagnostics);

public interface IXsltEngine
{
    string Name { get; }

    IReadOnlySet<XsltVersion> SupportedVersions { get; }

    Task<CompileResult> CompileAsync(string xslt, CancellationToken cancellationToken);

    Task<TransformResult> TransformAsync(
        ICompiledStylesheet stylesheet,
        Stream input,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken);
}
