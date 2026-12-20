namespace ZoatStudio.Projects;

/// <summary>Project file problems, in the ZS2xxx range with the other file-format checks. Keep in step with docs/diagnostics.md.</summary>
public static class ProjectDiagnosticCodes
{
    public const string ManifestMissing = "ZS2040";
    public const string ManifestAmbiguous = "ZS2041";
    public const string ManifestUnreadable = "ZS2042";
    public const string UnsupportedManifestVersion = "ZS2043";
    public const string PathOutsideProject = "ZS2044";
    public const string MappingFileMissing = "ZS2045";
}
