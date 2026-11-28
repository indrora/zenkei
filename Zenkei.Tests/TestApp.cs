using Avalonia;
using Avalonia.Headless;
using Xunit;

// One Avalonia application (and dispatcher) is shared by every [AvaloniaFact]; the
// editor also keeps some process-wide state (bitmap cache, log), so tests run serially.
[assembly: AvaloniaTestApplication(typeof(Zenkei.Tests.TestAppBuilder))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Zenkei.Tests;

/// <summary>
/// The real application — same styles and data templates — minus start-up side
/// effects: it does not read the developer's settings.json or create a main window.
/// </summary>
public class TestApp : App
{
    public override void OnFrameworkInitializationCompleted()
    {
        // Intentionally empty; see class summary.
    }
}

public static class TestAppBuilder
{
    // Skia with real (off-screen) drawing rather than the no-op headless renderer, so
    // image decoding works and windows can be rendered to bitmaps.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<TestApp>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
