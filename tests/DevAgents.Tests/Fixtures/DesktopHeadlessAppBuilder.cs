// -----------------------------------------------------------------------
// <copyright file="DesktopHeadlessAppBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Headless;

using DevAgents.Desktop;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.Views;

using SukiUI;

using TedToolkit.Localizations;

namespace DevAgents.Tests;

internal static class DesktopHeadlessAppBuilder
{
    private static readonly Lazy<HeadlessUnitTestSession> _session =
        new(() => HeadlessUnitTestSession.StartNew(typeof(DesktopHeadlessAppBuilder)));

    private static readonly SemaphoreSlim _dispatchGate = new(1);

    public static async Task<T> DispatchAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await _dispatchGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            return await _session.Value.Dispatch(async () =>
            {
                var application = Avalonia.Application.Current;
                var sukiTheme = application?.Styles.OfType<SukiTheme>().FirstOrDefault();
                var previousCulture = LocalizationSettings.Culture;
                var previousTheme = application?.RequestedThemeVariant;
                var previousSukiLocale = sukiTheme?.Locale;
                try
                {
                    return await action().ConfigureAwait(true);
                }
                finally
                {
                    if (!string.Equals(LocalizationSettings.Culture, previousCulture, StringComparison.Ordinal))
                    {
                        LocalizationSettings.Culture = previousCulture;
                        DesktopLocalizationResources.Apply(application);
                    }

                    if (sukiTheme is not null && !Equals(sukiTheme.Locale, previousSukiLocale))
                    {
                        sukiTheme.Locale = previousSukiLocale;
                    }

                    if (application is not null && previousTheme is not null && application.RequestedThemeVariant != previousTheme)
                    {
                        sukiTheme?.ChangeBaseTheme(previousTheme);
                        application.RequestedThemeVariant = previousTheme;
                    }
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _dispatchGate.Release();
        }
    }

    public static Task CloseMainWindowAsync(MainWindow window)
    {
        // Closing first cancels the monitors. Keep their services alive until the window actually closes.
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Close();
        return closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        // The Suki window uses platform popups and has no Avalonia popup overlay in its template.
        return AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions() { OverlayPopups = false, });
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