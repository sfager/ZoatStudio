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
    public const string ProjectExists = "ZS2046";
    public const string InvalidProjectName = "ZS2047";
    public const string FileNotAccepted = "ZS2048";
    public const string FileExists = "ZS2049";
    public const string InvalidMappingId = "ZS2050";
    public const string OperationCancelled = "ZS2051";
    public const string SaveFailed = "ZS2052";
    public const string SaveRefused = "ZS2053";
    public const string InvalidMappingRoot = "ZS2058";
    public const string NoMappingDocuments = "ZS2059";
    public const string EditedDuringAnalysis = "ZS2060";
    public const string Ejected = "ZS2061";
    public const string EjectedFileProblem = "ZS2062";
    public const string EjectRefused = "ZS2063";
}
