using Avalonia;
using Avalonia.Headless;
using SC.GUI.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace SC.GUI.Tests
{
    /// <summary>
    /// Runs the app headless (no OpenGL: the 3D view stays empty, but scene, selection and panels work).
    /// </summary>
    public class TestAppBuilder
    {
        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<App>()
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
