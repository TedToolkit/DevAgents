using Avalonia;
using Avalonia.Headless;

using TedToolkit.DevAgents.Desktop;

namespace TedToolkit.DevAgents.Tests;

internal static class DesktopHeadlessAppBuilder
{
    private static readonly Lazy<HeadlessUnitTestSession> _session =
        new(() => HeadlessUnitTestSession.StartNew(typeof(DesktopHeadlessAppBuilder)));

    public static HeadlessUnitTestSession Session
    {
        get
        {
            return _session.Value;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }

    [AfterEvery(HookType.TestSession)]
    public static async Task DisposeAsync()
    {
        if (!_session.IsValueCreated)
        {
            return;
        }

        await _session.Value.DisposeAsync().ConfigureAwait(false);
    }
}