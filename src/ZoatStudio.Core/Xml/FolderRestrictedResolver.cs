using System.Xml;

namespace ZoatStudio.Core.Xml;

/// <summary>Reads only from inside one folder. Anything else, including http, is refused.</summary>
public sealed class FolderRestrictedResolver(string folder) : XmlUrlResolver
{
    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;

    public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
    {
        if (!absoluteUri.IsFile)
        {
            throw new XmlException($"Only files inside '{folder}' may be loaded; '{absoluteUri}' was refused.");
        }
        var full = Path.GetFullPath(absoluteUri.LocalPath);
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(_root, comparison))
        {
            throw new XmlException($"Only files inside '{folder}' may be loaded; '{full}' was refused.");
        }
        return base.GetEntity(absoluteUri, role, ofObjectToReturn);
    }
}
