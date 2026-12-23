using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Settings;
using ZoatStudio.Mapping;
using ZoatStudio.Projects;
using ZoatStudio.Schema;

namespace ZoatStudio.Web.Services;

/// <summary>Service registration for the Web host. The JSON Schema validator list lives here, not in a shared project, so the opt-out is this host's choice.</summary>
public static class WebServices
{
    public static IReadOnlyList<IJsonSchemaValidator> SchemaValidators { get; } =
    [
#if ZOATSTUDIO_JSONSCHEMANET
        new ZoatStudio.Mapping.JsonSchemaNet.JsonSchemaNetValidator(),
#endif
        new HandWrittenJsonSchemaValidator(),
    ];

    public static IServiceCollection AddZoatStudio(this IServiceCollection services, string? settingsPath = null, IReadOnlyList<IJsonSchemaValidator>? validators = null)
    {
        services.AddSingleton<ISchemaAnalyzer, SchemaAnalyzer>();
        services.AddSingleton<IJsonSchemaValidator>(_ =>
            SchemaValidatorSelector.Select(
                validators ?? SchemaValidators, Environment.GetEnvironmentVariable(SchemaValidatorSelector.EnvironmentVariable), out var problem)
                ?? throw new InvalidOperationException(problem));
        services.AddSingleton(provider => new ProjectStore(new MappingSerializer(provider.GetRequiredService<IJsonSchemaValidator>())));
        services.AddSingleton(new RecentProjects(settingsPath ?? UserSettingsFile.DefaultPath()));
        services.AddSingleton(new AiSettingsLocation(settingsPath ?? UserSettingsFile.DefaultPath()));
        services.AddSingleton<IAiClientSource, ProviderClientSource>();
        services.AddScoped<WorkspaceState>();
        services.AddScoped<MappingWorkspace>();
        services.AddScoped<XsltWorkspace>();
        services.AddScoped<TestWorkspace>();
        return services;
    }
}
