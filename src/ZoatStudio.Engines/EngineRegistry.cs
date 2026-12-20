using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Engines;

/// <summary>Knows the available engines and picks one per XSLT version. The first engine added for a version is its default.</summary>
public sealed class EngineRegistry(IEnumerable<IXsltEngine> engines)
{
    private readonly List<IXsltEngine> _engines = [.. engines];

    public static EngineRegistry CreateDefault() => new([new XslCompiledTransformEngine()]);

    public IReadOnlyList<IXsltEngine> For(XsltVersion version) => _engines.Where(e => e.SupportedVersions.Contains(version)).ToList();

    /// <summary>The engine for a version, or ZS4001 when there is none (for example XSLT 2.0 before the XmlZoat adapter).</summary>
    public (IXsltEngine? Engine, Diagnostic? Problem) Resolve(XsltVersion version, string? preferredName = null)
    {
        var candidates = For(version);
        var engine = preferredName is null
            ? candidates.FirstOrDefault()
            : candidates.FirstOrDefault(e => string.Equals(e.Name, preferredName, StringComparison.OrdinalIgnoreCase)) ?? candidates.FirstOrDefault();
        return engine is not null
            ? (engine, null)
            : (null, new Diagnostic(Severity.Error, EngineDiagnosticCodes.NoEngine,
                $"No engine available for XSLT {(version == XsltVersion.V1_0 ? "1.0" : "2.0")}."));
    }
}
