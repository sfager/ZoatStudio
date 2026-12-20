using ZoatStudio.Core.Schema;

namespace ZoatStudio.Core.Abstractions;

public interface ISchemaAnalyzer
{
    Task<SchemaResult> AnalyzeAsync(SchemaInput input, CancellationToken cancellationToken);
}
