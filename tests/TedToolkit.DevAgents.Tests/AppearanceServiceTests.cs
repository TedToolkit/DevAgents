using System.Globalization;
using System.Text.Json;

using TedToolkit.DevAgents.Application.Appearance;
using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Tests;

internal sealed class AppearanceServiceTests
{
    [Test]
    [Arguments(AppearanceLanguage.English, "zh-CN", "en-US")]
    [Arguments(AppearanceLanguage.SimplifiedChinese, "en-US", "zh-CN")]
    [Arguments(AppearanceLanguage.System, "zh-CN", "zh-CN")]
    [Arguments(AppearanceLanguage.System, "zh-Hans-CN", "zh-CN")]
    [Arguments(AppearanceLanguage.System, "en-US", "en-US")]
    [Arguments(AppearanceLanguage.System, "fr-FR", "en-US")]
    public async Task CultureResolverMapsLanguagesDeterministicallyAsync(
        AppearanceLanguage language,
        string systemCultureName,
        string expectedCulture)
    {
        var resolved = AppearanceCultureResolver.Resolve(language, CultureInfo.GetCultureInfo(systemCultureName));
        await Assert.That(resolved).IsEqualTo(expectedCulture);
    }

    [Test]
    public async Task ReadFailureSurfacesErrorAndValidSaveRecoversAsync()
    {
        var store = new StubAppearanceStore() { ReadException = new JsonException("corrupt"), };
        using var service = new AppearanceService(store, new StubCultureProvider("en-US"));

        await Assert.That(service.State.Preference).IsEqualTo(new AppearancePreference());
        await Assert.That(service.State.PreferenceError).IsNotNull();

        var updated = new AppearancePreference(AppearanceLanguage.SimplifiedChinese, AppearanceTheme.Dark);
        var state = await service.SetPreferenceAsync(updated, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.Preference).IsEqualTo(updated);
        await Assert.That(state.ResolvedCulture).IsEqualTo("zh-CN");
        await Assert.That(state.PreferenceError).IsNull();
    }

    [Test]
    public async Task WriteFailureAndInvalidEnumsPreservePreviousPreferenceAsync()
    {
        var initial = new AppearancePreference(AppearanceLanguage.English, AppearanceTheme.Light);
        var store = new StubAppearanceStore() { Stored = initial, };
        using var service = new AppearanceService(store, new StubCultureProvider("en-US"));

        var invalid = new AppearancePreference((AppearanceLanguage)99, AppearanceTheme.Dark);
        var invalidResult = await service.SetPreferenceAsync(invalid, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(invalidResult.Preference).IsEqualTo(initial);
        await Assert.That(invalidResult.PreferenceError).IsNotNull();

        store.WriteException = new IOException("disk full");
        var failedResult = await service.SetPreferenceAsync(
            new AppearancePreference(AppearanceLanguage.SimplifiedChinese, AppearanceTheme.Dark),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(failedResult.Preference).IsEqualTo(initial);
        await Assert.That(failedResult.PreferenceError).IsNotNull();
    }

    [Test]
    public async Task ChangingLanguageDoesNotMutateProcessCulturesAsync()
    {
        var beforeCurrent = CultureInfo.CurrentCulture;
        var beforeUi = CultureInfo.CurrentUICulture;
        var store = new StubAppearanceStore();
        using var service = new AppearanceService(store, new StubCultureProvider("en-US"));

        var state = await service.SetPreferenceAsync(
            new AppearancePreference(AppearanceLanguage.SimplifiedChinese, AppearanceTheme.System),
            CancellationToken.None).ConfigureAwait(false);

        await Assert.That(state.ResolvedCulture).IsEqualTo("zh-CN");
        await Assert.That(CultureInfo.CurrentCulture).IsEqualTo(beforeCurrent);
        await Assert.That(CultureInfo.CurrentUICulture).IsEqualTo(beforeUi);
    }

    private sealed class StubAppearanceStore : IAppearancePreferenceStore
    {
        public AppearancePreference Stored { get; set; } = new();

        public Exception? ReadException { get; set; }

        public Exception? WriteException { get; set; }

        public AppearancePreference Read()
        {
            return ReadException is not null ? throw ReadException : Stored;
        }

        public void Write(AppearancePreference preference)
        {
            if (WriteException is not null)
            {
                throw WriteException;
            }

            Stored = preference;
        }
    }

    private sealed class StubCultureProvider(string culture) : ISystemCultureProvider
    {
        public CultureInfo CurrentUICulture { get; } = CultureInfo.GetCultureInfo(culture);
    }
}