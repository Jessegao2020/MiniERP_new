using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(MiniERP.UiHeadlessTests.TestAppBuilder))]

namespace MiniERP.UiHeadlessTests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<StylesOnlyApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

// Load the production AXAML resources and styles, but never run App's startup:
// it opens/migrates the real databases and resolves services from the live profile.
public sealed class StylesOnlyApp : Desktop.App
{
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not null)
            throw new InvalidOperationException("UI regression tests must not start the desktop app.");
    }
}
