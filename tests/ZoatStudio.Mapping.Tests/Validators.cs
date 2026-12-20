using ZoatStudio.Core.Abstractions;
using ZoatStudio.Mapping.JsonSchemaNet;

namespace ZoatStudio.Mapping.Tests;

internal static class Validators
{
    public static IEnumerable<TestCaseData> All()
    {
        yield return new TestCaseData(new HandWrittenJsonSchemaValidator()).SetArgDisplayNames("handwritten");
        yield return new TestCaseData(new JsonSchemaNetValidator()).SetArgDisplayNames("jsonschemanet");
    }

    public static IEnumerable<IJsonSchemaValidator> Instances() => [new HandWrittenJsonSchemaValidator(), new JsonSchemaNetValidator()];
}
