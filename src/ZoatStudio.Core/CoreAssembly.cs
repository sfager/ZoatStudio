namespace ZoatStudio.Core;

/// <summary>
/// Marker type for locating the ZoatStudio.Core assembly, for example in architecture tests.
/// </summary>
public static class CoreAssembly
{
    /// <summary>The ZoatStudio.Core assembly.</summary>
    public static System.Reflection.Assembly Assembly => typeof(CoreAssembly).Assembly;
}
