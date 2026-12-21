using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Mapping;

/// <summary>The outcome of one edit. When the edit is refused, <see cref="Definition"/> is the unchanged input and <see cref="Problem"/> says why.</summary>
public sealed record EditResult(MappingDefinition Definition, string? RuleId = null, Diagnostic? Problem = null)
{
    public bool Succeeded => Problem is null;
}
