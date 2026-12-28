// -----------------------------------------------------------------------
// <copyright file="AppearancePreferenceStoreTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Appearance;

namespace DevAgents.Tests;

internal sealed class AppearancePreferenceStoreTests
{
    /// <summary>First-run defaults and explicit appearance preferences survive reopening the atomic file store.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task PreferencesRoundTripAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "appearance.json");
        try
        {
            var store = new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(path));
            await Assert.That(store.Read()).IsEqualTo(new AppearancePreference());
            foreach (var language in Enum.GetValues<AppearanceLanguage>())
            {
                var preference = new AppearancePreference(language, AppearanceTheme.Dark);
                store.Write(preference);
                await Assert.That(new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(path)).Read()).IsEqualTo(preference);
            }

            foreach (var palette in Enum.GetValues<AppearancePalette>())
            {
                var custom = palette == AppearancePalette.Custom
                    ? new CustomThemePalette(
                        AppearancePalette.Nord,
                        new Dictionary<string, string>(StringComparer.Ordinal) { ["ActionPrimaryBrush"] = "#123456", },
                        new Dictionary<string, string>(StringComparer.Ordinal) { ["IconCategoryAiBrush"] = "#ABCDEF", })
                    : null;
                var preference = new AppearancePreference(AppearanceLanguage.English, AppearanceTheme.Light, palette, custom);
                store.Write(preference);
                await Assert.That(new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(path)).Read()).IsEqualTo(preference);
            }

            await File.WriteAllTextAsync(path, "{\"language\":\"English\",\"theme\":\"Dark\"}").ConfigureAwait(false);
            await Assert.That(new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(path)).Read())
                .IsEqualTo(new AppearancePreference(AppearanceLanguage.English, AppearanceTheme.Dark, AppearancePalette.Slate));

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

    /// <summary>Existing invalid appearance settings are not silently treated as a missing first-run file.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments("{")]
    [Arguments("{}")]
    [Arguments("{\"language\":\"Unknown\",\"theme\":\"Light\"}")]
    [Arguments("{\"language\":999,\"theme\":0}")]
    [Arguments("{\"language\":\"English\",\"theme\":\"Sepia\"}")]
    [Arguments("{\"language\":\"English\",\"theme\":\"Light\",\"palette\":\"Neon\"}")]
    [Arguments("{\"language\":\"English\",\"theme\":\"Light\",\"palette\":\"Custom\",\"customTheme\":{\"basePalette\":\"Custom\"}}")]
    [Arguments("{\"language\":\"English\",\"theme\":\"Light\",\"palette\":\"Custom\","
        + "\"customTheme\":{\"basePalette\":\"Slate\",\"light\":{\"SurfacePanelBrush\":\"not-a-color\"}}}")]
    public async Task InvalidPreferencesAreRejectedAsync(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, content).ConfigureAwait(false);
            var store = new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(path));
            await Assert.That(() => store.Read()).Throws<JsonException>();
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>An occupied destination causes write failure and preserves its existing contents.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task FailedWritePreservesDestinationAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "appearance.json");
        Directory.CreateDirectory(path);
        try
        {
            var sentinel = Path.Combine(path, "sentinel");
            await File.WriteAllTextAsync(sentinel, "untouched").ConfigureAwait(false);
            var store = new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(path));
            await Assert.That(() => store.Write(new AppearancePreference())).ThrowsException();
            await Assert.That(await File.ReadAllTextAsync(sentinel).ConfigureAwait(false)).IsEqualTo("untouched");
            await Assert.That(Directory.GetFiles(root).Length).IsEqualTo(0);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}