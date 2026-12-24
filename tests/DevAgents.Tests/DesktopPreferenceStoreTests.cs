// -----------------------------------------------------------------------
// <copyright file="DesktopPreferenceStoreTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Desktop;

namespace DevAgents.Tests;

internal sealed class DesktopPreferenceStoreTests
{
    [Test]
    public async Task PreferencesRoundTripAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "desktop.json");
        try
        {
            var store = new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(path));
            await Assert.That(store.Read()).IsEqualTo(new DesktopPreference(true));

            foreach (var closeToTray in new[] { false, true, })
            {
                var preference = new DesktopPreference(
                    closeToTray,
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["toggleNavigation"] = "Ctrl+Shift+B",
                        ["navigateBack"] = "",
                    });
                store.Write(preference);
                await Assert.That(new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(path)).Read()).IsEqualTo(preference);
            }

            store.Write(new DesktopPreference(true, new Dictionary<string, string>(StringComparer.Ordinal)));
            var emptyOverrides = new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(path)).Read();
            await Assert.That(emptyOverrides.ShortcutOverrides).IsNull();

            await Assert.That(Directory.GetFiles(root).Length).IsEqualTo(1);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Test]
    [Arguments("{")]
    [Arguments("{}")]
    [Arguments("{\"closeToTray\":\"yes\"}")]
    [Arguments("{\"closeToTray\":true,\"shortcutOverrides\":[]}")]
    [Arguments("{\"closeToTray\":true,\"shortcutOverrides\":{\"toggleNavigation\":123}}")]
    [Arguments("{\"closeToTray\":true,\"extra\":1}")]
    public async Task InvalidPreferencesAreRejectedAsync(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, content).ConfigureAwait(false);
            var store = new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(path));
            await Assert.That(() => store.Read()).Throws<JsonException>();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task FailedWritePreservesDestinationAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "desktop.json");
        Directory.CreateDirectory(path);
        try
        {
            var sentinel = Path.Combine(path, "sentinel");
            await File.WriteAllTextAsync(sentinel, "untouched").ConfigureAwait(false);
            var store = new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(path));
            await Assert.That(() => store.Write(new DesktopPreference(false))).ThrowsException();
            await Assert.That(await File.ReadAllTextAsync(sentinel).ConfigureAwait(false)).IsEqualTo("untouched");
            await Assert.That(Directory.GetFiles(root).Length).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}