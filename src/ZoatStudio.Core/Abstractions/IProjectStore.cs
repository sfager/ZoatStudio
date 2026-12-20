using ZoatStudio.Core.Projects;

namespace ZoatStudio.Core.Abstractions;

public interface IProjectStore
{
    /// <summary>Opens a project folder, or a path to its manifest file. Problems come back as diagnostics.</summary>
    Task<ProjectResult> OpenAsync(string folder, CancellationToken cancellationToken);

    Task SaveAsync(ZoatStudioProject project, CancellationToken cancellationToken);
}
