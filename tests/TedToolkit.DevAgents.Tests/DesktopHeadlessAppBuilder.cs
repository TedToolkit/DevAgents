using Avalonia;
using Avalonia.Headless;

using TedToolkit.DevAgents.Desktop;

namespace TedToolkit.DevAgents.Tests;

internal static class DesktopHeadlessAppBuilder
{
    private static readonly Lazy<HeadlessUnitTestSession> _session =
        new(() => HeadlessUnitTestSession.StartNew(typeof(DesktopHeadlessAppBuilder)));

    private static readonly SemaphoreSlim _dispatchGate = new(1);

    public static async Task<T> DispatchAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await _dispatchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await _session.Value.Dispatch<T>(action, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _dispatchGate.Release();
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