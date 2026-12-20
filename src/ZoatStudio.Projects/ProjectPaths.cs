namespace ZoatStudio.Projects;

/// <summary>Turns the project's relative "/" paths into full paths, refusing any that leave the project folder.</summary>
public static class ProjectPaths
{
    public static bool TryResolve(string folder, string relative, out string fullPath)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        fullPath = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return !Path.IsPathRooted(relative) && fullPath.StartsWith(root, comparison);
    }

    public static string ToRelative(string folder, string fullPath) =>
        Path.GetRelativePath(folder, fullPath).Replace(Path.DirectorySeparatorChar, '/');
}
