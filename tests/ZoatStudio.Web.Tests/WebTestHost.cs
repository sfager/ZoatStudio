using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Mapping;
using ZoatStudio.Web.Components.Layout;
using ZoatStudio.Web.Services;

namespace ZoatStudio.Web.Tests;

/// <summary>
/// One BunitContext per test (NUnit shares a fixture instance between tests, so the context is not the fixture's base class).
/// Dispose it at the end of the test with <c>await using var host = new WebTestHost();</c> (MudBlazor's services are async-disposable).
/// </summary>
public sealed class WebTestHost : IAsyncDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "zoat-web-" + Guid.NewGuid().ToString("N"));

    public WebTestHost()
    {
        Directory.CreateDirectory(_folder);
        Context = new BunitContext();
        Context.JSInterop.Mode = JSRuntimeMode.Loose;
        Context.Services.AddMudServices();
        Context.Services.AddZoatStudio(SettingsFile, [new HandWrittenJsonSchemaValidator()]);
    }

    public BunitContext Context { get; }

    public string SettingsFile => Path.Combine(_folder, "settings.json");

    /// <summary>A folder that belongs to this test and is removed with it.</summary>
    public string NewFolder(string name = "work") => Path.Combine(_folder, name);

    public WorkspaceState State => Context.Services.GetRequiredService<WorkspaceState>();

    /// <summary>A temporary copy of a fixture project, so tests never write into the fixtures.</summary>
    public string CopyProject(string fixture = "customer-integration")
    {
        var target = NewFolder("copy-" + Guid.NewGuid().ToString("N")[..6]);
        Copy(Fixtures.Path("projects", fixture), target);
        return target;
    }

    /// <summary>Renders a page inside the real layout, so the Mud providers, command bar, explorer and diagnostics panel are present.</summary>
    public IRenderedComponent<MainLayout> RenderInLayout<TPage>() where TPage : IComponent =>
        Context.Render<MainLayout>(parameters => parameters.Add(layout => layout.Body, builder =>
        {
            builder.OpenComponent<TPage>(0);
            builder.CloseComponent();
        }));

    /// <summary>
    /// Waits until the rendered markup has stopped changing. Components refresh themselves through queued renders after an
    /// action (and a root suggestion or a model load finishes a little later), so a test that finds an element right after
    /// acting can hold one that is about to be replaced.
    /// </summary>
    public static void Settle(IRenderedComponent<MainLayout> layout)
    {
        var last = layout.Markup;
        var stable = 0;
        for (var attempt = 0; attempt < 200 && stable < 4; attempt++)
        {
            Thread.Sleep(10);
            var now = layout.Markup;
            stable = now == last ? stable + 1 : 0;
            last = now;
        }
    }

    /// <summary>Puts diagnostics into the state the way a failed operation would, and renders the component again.</summary>
    public async Task SetDiagnosticsAsync(IRenderedComponent<ZoatStudio.Web.Components.Shell.DiagnosticsPanel> panel, params ZoatStudio.Core.Diagnostics.Diagnostic[] diagnostics)
    {
        await panel.InvokeAsync(() => State.Report(diagnostics));
    }

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
        foreach (var directory in Directory.GetDirectories(from))
        {
            Copy(directory, Path.Combine(to, Path.GetFileName(directory)));
        }
    }
}
