// -----------------------------------------------------------------------
// <copyright file="DesktopHeadlessAppBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Headless;

using SukiUI;

using TedToolkit.DevAgents.Desktop;
using TedToolkit.DevAgents.Desktop.Services;
using TedToolkit.Localizations;

namespace TedToolkit.DevAgents.Tests;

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
                var previousCulture = LocalizationSettings.Culture;
                var previousTheme = Avalonia.Application.Current?.RequestedThemeVariant;
                try
                {
                    return await action().ConfigureAwait(true);
                }
                finally
                {
                    LocalizationSettings.Culture = previousCulture;
                    DesktopLocalizationResources.Apply(Avalonia.Application.Current);
                    if (Avalonia.Application.Current is { } application)
                    {
                        var sukiTheme = application.Styles.OfType<SukiTheme>().FirstOrDefault();
                        if (sukiTheme is not null)
                        {
                            sukiTheme.Locale = previousCulture;
                            if (previousTheme is not null)
                            {
                                sukiTheme.ChangeBaseTheme(previousTheme);
                            }
                        }

                        if (previousTheme is not null)
                        {
                            application.RequestedThemeVariant = previousTheme;
                        }
                    }
                }
            }, cancellationToken).ConfigureAwait(false);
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