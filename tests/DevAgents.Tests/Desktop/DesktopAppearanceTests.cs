// -----------------------------------------------------------------------
// <copyright file="DesktopAppearanceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Appearance;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;
using DevAgents.Desktop;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Appearance;

using Material.Icons.Avalonia;

using SukiUI;

using TedToolkit.Localizations;

namespace DevAgents.Tests;

internal sealed class DesktopAppearanceTests
{
    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task AppearanceTabExposesSelectorsSwitchesImmediatelyAndPersistsAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-appearance-{Guid.NewGuid():N}");
        var path = Path.Combine(root, "appearance.json");
        try
        {
            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                var store = new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(path));
                var cultureProvider = new AppearanceFixture();
                using var appearance = new AppearanceService(store, cultureProvider);
                var runtimeFixture = new RuntimeFixture();
                using var runtime = runtimeFixture.CreateService();
                using var workspaceFixture = new WorkspaceFixture();
                var workspace = workspaceFixture.Service;

                var model = new WorkspaceViewModel(new DesktopChatFixture(),
                    runtime, workspace, appearance);
                var settings = new RuntimeSettingsView() { DataContext = model, };
                var window = new Window() { Content = settings, };
                window.Show();
                Dispatcher.UIThread.RunJobs();

                try
                {
                    async Task WaitForAppearanceAsync()
                    {
                        await model.PendingAppearanceSave.ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                    }

                    settings.SelectAppearance();
                    Dispatcher.UIThread.RunJobs();

                    var languageSelector = settings.FindControl<ComboBox>("LanguageSelector")!;
                    var themeSelector = settings.FindControl<ComboBox>("ThemeSelector")!;
                    var paletteSelector = settings.FindControl<ItemsControl>("PaletteSelector")!;
                    await Assert.That(languageSelector.ItemCount).IsEqualTo(11);
                    await Assert.That(themeSelector.ItemCount).IsEqualTo(3);
                    await Assert.That(paletteSelector.ItemCount).IsEqualTo(7);
                    await Assert.That(Localization.Issues.SearchQueryPlaceholder).Contains("Search issues");

                    var appearancePanel = settings.FindControl<Control>("AppearancePanel")!;
                    var appearanceTexts = appearancePanel.GetVisualDescendants()
                        .OfType<TextBlock>()
                        .Select(text => text.Text)
                        .ToArray();
                    await Assert.That(appearanceTexts).DoesNotContain("Unavailable");

                    var textFont = settings.FindControl<ComboBox>("TextFontSelector")!;
                    var codeFont = settings.FindControl<ComboBox>("CodeFontSelector")!;
                    var textPreview = settings.FindControl<TextBlock>("TextFontPreview")!;
                    var codePreview = settings.FindControl<TextBlock>("CodeFontPreview")!;
                    await Assert.That(textPreview.FontFamily.Name).IsEqualTo("IBM Plex Sans SC");
                    await Assert.That(codePreview.FontFamily.Name).IsEqualTo("Maple Mono Normal NL CN");
                    textFont.SelectedItem = "Maple Mono Normal NL CN";
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(textPreview.FontFamily.Name).IsEqualTo("Maple Mono Normal NL CN");
                    codeFont.SelectedItem = "IBM Plex Sans SC";
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(codePreview.FontFamily.Name).IsEqualTo("IBM Plex Sans SC");
                    await Assert.That(store.Read().TextFont).IsEqualTo("Maple Mono Normal NL CN");
                    await Assert.That(store.Read().CodeFont).IsEqualTo("IBM Plex Sans SC");
                    model.ResetFontsCommand.Execute(null);
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(textPreview.FontFamily.Name).IsEqualTo("IBM Plex Sans SC");
                    await Assert.That(codePreview.FontFamily.Name).IsEqualTo("Maple Mono Normal NL CN");
                    await Assert.That(store.Read().TextFont).IsNull();
                    await Assert.That(store.Read().CodeFont).IsNull();

                    themeSelector.SelectedIndex = 2;
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(Avalonia.Application.Current!.RequestedThemeVariant).IsEqualTo(ThemeVariant.Dark);

                    themeSelector.SelectedIndex = 1;
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(Avalonia.Application.Current!.RequestedThemeVariant).IsEqualTo(ThemeVariant.Light);

                    themeSelector.SelectedIndex = 0;
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(Avalonia.Application.Current!.RequestedThemeVariant).IsEqualTo(ThemeVariant.Default);

                    int FindLanguageIndex(AppearanceLanguage target)
                    {
                        for (var index = 0; index < model.LanguageOptions.Count; index++)
                        {
                            if (model.LanguageOptions[index].Value == target)
                            {
                                return index;
                            }
                        }

                        throw new InvalidOperationException($"Language option {target} not found.");
                    }

                    var chineseIndex = FindLanguageIndex(AppearanceLanguage.SimplifiedChinese);
                    var englishIndex = FindLanguageIndex(AppearanceLanguage.English);
                    var systemIndex = FindLanguageIndex(AppearanceLanguage.System);

                    languageSelector.SelectedIndex = chineseIndex;
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(LocalizationSettings.Culture).IsEqualTo("zh-CN");
                    await Assert.That(Avalonia.Application.Current!.Styles.OfType<SukiTheme>().First().Locale).IsEqualTo("zh-CN");
                    await Assert.That(settings.FindControl<TextBlock>("AppearanceHeading")!.Text).IsEqualTo("外观");
                    await Assert.That(model.RunStatus).IsEqualTo("空闲");
                    await Assert.That(Localization.Issues.SearchQueryPlaceholder).Contains("搜索 Issues");
                    await Assert.That(model.LanguageOptions[systemIndex].Label).IsEqualTo("跟随系统");
                    await Assert.That(model.LanguageOptions[englishIndex].Label).IsEqualTo("English");
                    await Assert.That(model.LanguageOptions[chineseIndex].Label).IsEqualTo("简体中文");
                    await Assert.That(model.ThemeOptions[1].Label).IsEqualTo("浅色");
                    await Assert.That(model.ThemeOptions[2].Label).IsEqualTo("深色");

                    var welcomeView = new WorkspaceWelcomeView() { DataContext = model.Browser, };
                    var welcomeWindow = new Window() { Content = welcomeView, };
                    welcomeWindow.Show();
                    Dispatcher.UIThread.RunJobs();
                    try
                    {
                        var welcomeTexts = welcomeView.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
                        await Assert.That(welcomeTexts).Contains("添加工作区");

                        languageSelector.SelectedIndex = englishIndex;
                        await WaitForAppearanceAsync().ConfigureAwait(true);
                        await Assert.That(LocalizationSettings.Culture).IsEqualTo("en-US");
                        await Assert.That(Avalonia.Application.Current!.Styles.OfType<SukiTheme>().First().Locale).IsEqualTo("en-US");
                        await Assert.That(settings.FindControl<TextBlock>("AppearanceHeading")!.Text).IsEqualTo("Appearance");
                        await Assert.That(Localization.Issues.SearchQueryPlaceholder).Contains("Search issues");
                        welcomeTexts = welcomeView.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
                        await Assert.That(welcomeTexts).Contains("Add workspace");
                    }
                    finally
                    {
                        welcomeWindow.Close();
                    }

                    var allLanguages = new (AppearanceLanguage Language, string Culture, string Heading, string SukiClose)[]
                    {
                        (AppearanceLanguage.English, "en-US", "Appearance", "Close"),
                        (AppearanceLanguage.German, "de-DE", "Erscheinungsbild", "Schließen"),
                        (AppearanceLanguage.Spanish, "es-ES", "Apariencia", "Cerrar"),
                        (AppearanceLanguage.French, "fr-FR", "Apparence", "Fermer"),
                        (AppearanceLanguage.Italian, "it-IT", "Aspetto", "Chiudi"),
                        (AppearanceLanguage.Japanese, "ja-JP", "外観", "閉じる"),
                        (AppearanceLanguage.Dutch, "nl-NL", "Weergave", "Sluiten"),
                        (AppearanceLanguage.Portuguese, "pt-PT", "Aspeto", "Fechar"),
                        (AppearanceLanguage.Russian, "ru-RU", "Оформление", "Закрыть"),
                        (AppearanceLanguage.SimplifiedChinese, "zh-CN", "外观", "关闭"),
                    };
                    foreach (var (language, expectedCulture, expectedHeading, expectedSukiClose) in allLanguages)
                    {
                        languageSelector.SelectedIndex = FindLanguageIndex(language);
                        await WaitForAppearanceAsync().ConfigureAwait(true);
                        await Assert.That(LocalizationSettings.Culture).IsEqualTo(expectedCulture);
                        var sukiLocale = Avalonia.Application.Current!.Styles.OfType<SukiTheme>().First().Locale;
                        await Assert.That(sukiLocale).IsEqualTo(expectedCulture);
                        await Assert.That(settings.FindControl<TextBlock>("AppearanceHeading")!.Text).IsEqualTo(expectedHeading);
                        var foundClose = Avalonia.Application.Current!.TryFindResource("STRING_PROMPT_CLOSE", out var sukiClose);
                        await Assert.That(foundClose).IsTrue();
                        await Assert.That(sukiClose?.ToString()).IsEqualTo(expectedSukiClose);
                    }

                    cultureProvider.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
                    languageSelector.SelectedIndex = systemIndex;
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(LocalizationSettings.Culture).IsEqualTo("fr-FR");
                    await Assert.That(settings.FindControl<TextBlock>("AppearanceHeading")!.Text).IsEqualTo("Apparence");

                    cultureProvider.CurrentUICulture = CultureInfo.GetCultureInfo("ko-KR");
                    languageSelector.SelectedIndex = chineseIndex;
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    languageSelector.SelectedIndex = systemIndex;
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(LocalizationSettings.Culture).IsEqualTo("en-US");
                    await Assert.That(settings.FindControl<TextBlock>("AppearanceHeading")!.Text).IsEqualTo("Appearance");

                    languageSelector.SelectedIndex = chineseIndex;
                    themeSelector.SelectedIndex = 2;
                    model.SelectPaletteCommand.Execute(AppearancePalette.Nord);
                    model.SelectPaletteCommand.Execute(AppearancePalette.Catppuccin);
                    model.SelectPaletteCommand.Execute(AppearancePalette.WarmPaper);
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(model.SelectedPalette).IsEqualTo(AppearancePalette.WarmPaper);
                    await model.StopAsync().ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                }

                using var reopenedAppearance = new AppearanceService(
                    new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(path)),
                    cultureProvider);
                await Assert.That(reopenedAppearance.State.Preference)
                    .IsEqualTo(new AppearancePreference(
                        AppearanceLanguage.SimplifiedChinese,
                        AppearanceTheme.Dark,
                        AppearancePalette.WarmPaper));
                await Assert.That(reopenedAppearance.State.ResolvedCulture).IsEqualTo("zh-CN");
                DesktopThemePalettes.Apply(Avalonia.Application.Current!, AppearancePalette.Slate);
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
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
    public async Task LocalizationDictionariesContainMatchingNonEmptyKeysAsync()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "DevAgents.slnx")))
        {
            root = root.Parent ?? throw new DirectoryNotFoundException("Repository root not found.");
        }

        var localizationsDirectory = Path.Combine(root.FullName, "src", "DevAgents.Desktop", "Localizations");
        var baseJson = JsonNode.Parse(await File.ReadAllTextAsync(
            Path.Combine(localizationsDirectory, "Localization.json")).ConfigureAwait(false))!.AsObject();
        var baseKeys = Flatten(baseJson).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        await Assert.That(baseKeys.Count).IsGreaterThan(0);

        var expectedCultures = new[]
        {
            "de-DE",
            "es-ES",
            "fr-FR",
            "it-IT",
            "ja-JP",
            "nl-NL",
            "pt-PT",
            "ru-RU",
            "zh-CN",
        };
        var actualCultures = Directory.GetFiles(localizationsDirectory, "Localization.*.json")
            .Select(file => Path.GetFileNameWithoutExtension(file)["Localization.".Length..])
            .Order(StringComparer.Ordinal)
            .ToArray();
        await Assert.That(actualCultures.SequenceEqual(expectedCultures, StringComparer.Ordinal)).IsTrue();

        foreach (var culture in expectedCultures)
        {
            var localeJson = JsonNode.Parse(await File.ReadAllTextAsync(
                Path.Combine(localizationsDirectory, $"Localization.{culture}.json")).ConfigureAwait(false))!.AsObject();
            var localeKeys = Flatten(localeJson).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

            await Assert.That(localeKeys.Count).IsEqualTo(baseKeys.Count);
            foreach (var pair in baseKeys)
            {
                await Assert.That(localeKeys.TryGetValue(pair.Key, out var localized)).IsTrue();
                await Assert.That(string.IsNullOrWhiteSpace(localized)).IsFalse();

                var expectedPlaceholders = ExtractPlaceholders(pair.Value);
                var actualPlaceholders = ExtractPlaceholders(localized!);
                await Assert.That(actualPlaceholders.SequenceEqual(expectedPlaceholders, StringComparer.Ordinal)).IsTrue();
            }
        }
    }

    /// <summary>Every localization resource referenced by a desktop view is available at runtime.</summary>
    [Test]
    public async Task DesktopMarkupUsesRegisteredLocalizationResourcesAsync()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "DevAgents.slnx")))
        {
            root = root.Parent ?? throw new DirectoryNotFoundException("Repository root not found.");
        }

        var desktop = Path.Combine(root.FullName, "src", "DevAgents.Desktop");
        var files = Directory.EnumerateFiles(desktop, "*.axaml", SearchOption.AllDirectories)
            .Where(file => Path.GetRelativePath(desktop, file).Split(Path.DirectorySeparatorChar)[0] is not ("bin" or "obj"));
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var markup = await File.ReadAllTextAsync(file).ConfigureAwait(false);
            keys.UnionWith(_localizedResourceRegex.Matches(markup).Select(match => match.Value));
        }

        await Assert.That(keys.Count).IsGreaterThan(0);
        var resources = DesktopLocalizationResources.Build();
        var missing = keys.Where(key => !resources.TryGetValue(key, out var value) || value is not string { Length: > 0, })
            .Order(StringComparer.Ordinal).ToArray();
        await Assert.That(missing).IsEmpty();
    }

    [Test]
    public async Task ThemeResourcesAndBrushesUpdateBetweenLightAndDarkThemesAsync()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "DevAgents.slnx")))
        {
            root = root.Parent ?? throw new DirectoryNotFoundException("Repository root not found.");
        }

        var themeColorsPath = Path.Combine(root.FullName, "src", "DevAgents.Desktop", "Styles", "ThemeColors.axaml");
        var themeColorsMarkup = await File.ReadAllTextAsync(themeColorsPath).ConfigureAwait(false);
        await Assert.That(themeColorsMarkup).DoesNotContain("Prototype");

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(() =>
        {
            var app = Avalonia.Application.Current!;
            var previous = app.RequestedThemeVariant;
            string[] expectedKeys =
            [
                "PopupSurfaceBrush",
                "PopupBorderBrush",
                "StatusInfoBrush",
                "StatusSuccessBrush",
                "StatusWarningBrush",
                "StatusDangerBrush",
                "StatusNeutralBrush",
                "StatusCreditsBrush",
                "GraphEdgeBrush",
                "AnnotationHighlightBrush",
                "UsageTrackBrush",
                "IconCategoryWorkspaceBrush",
                "IconCategoryCodeBrush",
                "IconCategoryExecutionBrush",
                "IconCategoryAiBrush",
                "IconCategoryGitBrush",
                "IconCategoryDangerBrush",
                "BrandCodexBrush",
                "BrandClaudeBrush",
                "BrandGeminiBrush",
                "BrandAcpBrush",
            ];

            try
            {
                app.RequestedThemeVariant = ThemeVariant.Light;
                Dispatcher.UIThread.RunJobs();
                foreach (var key in expectedKeys)
                {
                    if (!app.TryGetResource(key, ThemeVariant.Light, out var lightValue)
                        || lightValue is not Avalonia.Media.ISolidColorBrush)
                    {
                        throw new InvalidOperationException($"Missing Light theme brush resource '{key}'.");
                    }
                }

                var lightStatusInfo = ThemeBrushes.StatusInfo.Color;
                var lightGraphEdge = ThemeBrushes.GraphEdge.Color;
                var lightUsageTrack = ThemeBrushes.UsageTrack.Color;
                var lightWorkspace = ThemeBrushes.IconCategoryWorkspace.Color;
                var lightAi = ThemeBrushes.IconCategoryAi.Color;
                var lightBrandClaude = ThemeBrushes.BrandClaude.Color;

                app.RequestedThemeVariant = ThemeVariant.Dark;
                Dispatcher.UIThread.RunJobs();
                foreach (var key in expectedKeys)
                {
                    if (!app.TryGetResource(key, ThemeVariant.Dark, out var darkValue)
                        || darkValue is not Avalonia.Media.ISolidColorBrush)
                    {
                        throw new InvalidOperationException($"Missing Dark theme brush resource '{key}'.");
                    }
                }

                if (ThemeBrushes.StatusInfo.Color == lightStatusInfo || ThemeBrushes.GraphEdge.Color == lightGraphEdge
                    || ThemeBrushes.UsageTrack.Color == lightUsageTrack
                    || ThemeBrushes.IconCategoryWorkspace.Color == lightWorkspace
                    || ThemeBrushes.IconCategoryAi.Color == lightAi
                    || ThemeBrushes.BrandClaude.Color == lightBrandClaude)
                {
                    throw new InvalidOperationException("ThemeBrushes did not update when RequestedThemeVariant switched to Dark.");
                }
            }
            finally
            {
                app.RequestedThemeVariant = previous;
                Dispatcher.UIThread.RunJobs();
            }

            return Task.FromResult(true);
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task AllBuiltInThemePalettesProvideCompleteLightAndDarkTokensAndSyncBrushesAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(() =>
        {
            var app = Avalonia.Application.Current!;
            var previousVariant = app.RequestedThemeVariant;
            string[] expectedKeys =
            [
                "SurfacePanelBrush",
                "SurfaceCanvasBrush",
                "SurfaceRaisedBrush",
                "SurfaceInsetBrush",
                "SurfaceBadgeBrush",
                "SurfaceHoverBrush",
                "SurfaceFooterBrush",
                "SurfaceSelectedBrush",
                "InputSurfaceBrush",
                "InputSurfaceHoverBrush",
                "InputSurfaceDisabledBrush",
                "InputBorderBrush",
                "InputBorderHoverBrush",
                "InputBorderFocusBrush",
                "PopupSurfaceBrush",
                "PopupBorderBrush",
                "BorderSelectionBrush",
                "BorderOutlineBrush",
                "BorderDividerBrush",
                "GraphEdgeBrush",
                "TextMutedBrush",
                "TextSecondaryBrush",
                "TextPrimaryBrush",
                "TextHeadingBrush",
                "TextDangerBrush",
                "ActionPrimaryBrush",
                "ActionPrimaryHoverBrush",
                "ActionDangerBrush",
                "ActionDangerHoverBrush",
                "ActionForegroundBrush",
                "PrimarySplitDividerBrush",
                "LinkBrush",
                "AccentTextBrush",
                "TextSelectionBrush",
                "TextSelectionForegroundBrush",
                "AnnotationHighlightBrush",
                "AnnotationQuoteBorderBrush",
                "StatusInfoBrush",
                "StatusSuccessBrush",
                "StatusWarningBrush",
                "StatusDangerBrush",
                "StatusNeutralBrush",
                "StatusCreditsBrush",
                "ActivityStateInfoSurfaceBrush",
                "ActivityStateInfoBorderBrush",
                "ActivityStateSuccessSurfaceBrush",
                "ActivityStateSuccessBorderBrush",
                "ActivityStateWarningSurfaceBrush",
                "ActivityStateWarningBorderBrush",
                "ActivityStateDangerSurfaceBrush",
                "ActivityStateDangerBorderBrush",
                "UsageTrackBrush",
                "UsageUnavailableBrush",
                "UsageWashBrush",
                "UsageCreditsTrackBrush",
                "UsageCutoutBrush",
                "IconCategoryWorkspaceBrush",
                "IconCategoryCodeBrush",
                "IconCategoryExecutionBrush",
                "IconCategoryAiBrush",
                "IconCategoryGitBrush",
                "IconCategoryDangerBrush",
                "BrandCodexBrush",
                "BrandClaudeBrush",
                "BrandGeminiBrush",
                "BrandAcpBrush",
            ];

            var builtInPalettes = Enum.GetValues<AppearancePalette>()
                .Where(palette => palette != AppearancePalette.Custom)
                .ToArray();
            var seenCanvasColors = new HashSet<Avalonia.Media.Color>();
            try
            {
                app.RequestedThemeVariant = ThemeVariant.Light;
                DesktopThemePalettes.Apply(app, AppearancePalette.Slate);
                app.TryGetResource("SurfaceCanvasBrush", ThemeVariant.Light, out var slateBrush);
                DesktopThemePalettes.Apply(app, AppearancePalette.WarmPaper);
                app.TryGetResource("SurfaceCanvasBrush", ThemeVariant.Light, out var warmPaperBrush);
                if (!ReferenceEquals(slateBrush, warmPaperBrush))
                {
                    throw new InvalidOperationException("Expected in-place brush mutation without replacing resource instances.");
                }

                foreach (var palette in builtInPalettes)
                {
                    app.RequestedThemeVariant = ThemeVariant.Light;
                    DesktopThemePalettes.Apply(app, palette);
                    Dispatcher.UIThread.RunJobs();
                    foreach (var key in expectedKeys)
                    {
                        if (!app.TryGetResource(key, ThemeVariant.Light, out var lightValue)
                            || lightValue is not Avalonia.Media.ISolidColorBrush)
                        {
                            throw new InvalidOperationException($"Missing Light brush '{key}' in palette {palette}.");
                        }
                    }

                    app.TryGetResource("SurfaceCanvasBrush", ThemeVariant.Light, out var lightCanvasRes);
                    var lightCanvas = ((Avalonia.Media.ISolidColorBrush)lightCanvasRes!).Color;
                    seenCanvasColors.Add(lightCanvas);

                    app.RequestedThemeVariant = ThemeVariant.Dark;
                    DesktopThemePalettes.Apply(app, palette);
                    Dispatcher.UIThread.RunJobs();
                    foreach (var key in expectedKeys)
                    {
                        if (!app.TryGetResource(key, ThemeVariant.Dark, out var darkValue)
                            || darkValue is not Avalonia.Media.ISolidColorBrush)
                        {
                            throw new InvalidOperationException($"Missing Dark brush '{key}' in palette {palette}.");
                        }
                    }

                    app.TryGetResource("SurfaceCanvasBrush", ThemeVariant.Dark, out var darkCanvasRes);
                    var darkCanvas = ((Avalonia.Media.ISolidColorBrush)darkCanvasRes!).Color;
                    if (darkCanvas == lightCanvas)
                    {
                        throw new InvalidOperationException($"Expected distinct Light/Dark canvas colors for {palette}.");
                    }

                    var lightPreview = DesktopThemePalettes.GetPreview(palette, isDark: false);
                    var darkPreview = DesktopThemePalettes.GetPreview(palette, isDark: true);
                    if (lightPreview == darkPreview)
                    {
                        throw new InvalidOperationException($"Expected distinct Light/Dark previews for {palette}.");
                    }
                }

                if (DesktopThemePalettes.KnownBrushKeys.Count != 66)
                {
                    var count = DesktopThemePalettes.KnownBrushKeys.Count;
                    throw new InvalidOperationException($"Expected 66 known brush keys, found {count}.");
                }

                if (seenCanvasColors.Count != builtInPalettes.Length)
                {
                    throw new InvalidOperationException("Expected every built-in palette to define a distinct canvas color.");
                }
            }
            finally
            {
                app.RequestedThemeVariant = previousVariant;
                DesktopThemePalettes.Apply(app, AppearancePalette.Slate);
                Dispatcher.UIThread.RunJobs();
            }

            return Task.FromResult(true);
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task CustomThemePaletteOverridesExportImportAndResetWorkAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-custom-theme-{Guid.NewGuid():N}");
        var path = Path.Combine(root, "appearance.json");
        try
        {
            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                var store = new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(path));
                using var appearance = new AppearanceService(store, new AppearanceFixture());
                using var runtime = new RuntimeFixture().CreateService();
                using var workspaceFixture = new WorkspaceFixture();
                var model = new WorkspaceViewModel(
                    new DesktopChatFixture(),
                    runtime,
                    workspaceFixture.Service,
                    appearance);
                var settings = new RuntimeSettingsView() { DataContext = model, };
                var window = new Window() { Content = settings, };
                window.Show();
                Dispatcher.UIThread.RunJobs();

                try
                {
                    async Task WaitForAppearanceAsync()
                    {
                        await model.PendingAppearanceSave.ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                    }

                    settings.SelectAppearance();
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(settings.FindControl<Control>("AppearancePanel")!.IsVisible).IsTrue();
                    await Assert.That(settings.FindControl<Control>("GeneralPanel")!.IsVisible).IsFalse();

                    var generalIconColor = ((ISolidColorBrush)settings.FindControl<Button>("GeneralNavButton")!
                        .GetVisualDescendants().OfType<MaterialIcon>().First().Foreground!).Color;
                    var appearanceIconColor = ((ISolidColorBrush)settings.FindControl<Button>("AppearanceNavButton")!
                        .GetVisualDescendants().OfType<MaterialIcon>().First().Foreground!).Color;
                    var shortcutsIconColor = ((ISolidColorBrush)settings.FindControl<Button>("ShortcutsNavButton")!
                        .GetVisualDescendants().OfType<MaterialIcon>().First().Foreground!).Color;
                    await Assert.That(generalIconColor).IsNotEqualTo(appearanceIconColor);
                    await Assert.That(appearanceIconColor).IsNotEqualTo(shortcutsIconColor);
                    await Assert.That(generalIconColor).IsNotEqualTo(shortcutsIconColor);

                    model.SelectPaletteCommand.Execute(AppearancePalette.Custom);
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(model.IsCustomPaletteSelected).IsTrue();

                    model.SetCustomEditingVariantCommand.Execute(false);
                    var panelItem = model.CustomColorGroups
                        .SelectMany(group => group.Items)
                        .First(item => item.Key == "SurfacePanelBrush");
                    panelItem.HexText = "#112233";
                    panelItem.CommitHexText();
                    panelItem.PreparePicker();
                    await Assert.That(panelItem.Hue).IsGreaterThan(0);
                    await WaitForAppearanceAsync().ConfigureAwait(true);

                    var app = Avalonia.Application.Current!;
                    app.TryGetResource("SurfacePanelBrush", ThemeVariant.Light, out var lightPanel);
                    await Assert.That(((Avalonia.Media.ISolidColorBrush)lightPanel!).Color)
                        .IsEqualTo(Avalonia.Media.Color.Parse("#112233"));

                    model.SetCustomEditingVariantCommand.Execute(true);
                    var panelItemAfterToggle = model.CustomColorGroups
                        .SelectMany(group => group.Items)
                        .First(item => item.Key == "SurfacePanelBrush");
                    await Assert.That(ReferenceEquals(panelItem, panelItemAfterToggle)).IsTrue();
                    var aiItem = model.CustomColorGroups
                        .SelectMany(group => group.Items)
                        .First(item => item.Key == "IconCategoryAiBrush");
                    aiItem.HexText = "#AABBCC";
                    aiItem.CommitHexText();
                    await WaitForAppearanceAsync().ConfigureAwait(true);

                    model.SelectedTheme = model.ThemeOptions[2];
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    await Assert.That(ThemeBrushes.IconCategoryAi.Color)
                        .IsEqualTo(Avalonia.Media.Color.Parse("#AABBCC"));

                    var exportedJson = model.ExportCustomThemeJson();
                    await Assert.That(exportedJson).Contains("#112233");
                    await Assert.That(exportedJson).Contains("#AABBCC");

                    model.ResetCustomThemeCommand.Execute(null);
                    await WaitForAppearanceAsync().ConfigureAwait(true);
                    var aiItemAfterReset = model.CustomColorGroups
                        .SelectMany(group => group.Items)
                        .First(item => item.Key == "IconCategoryAiBrush");
                    await Assert.That(ReferenceEquals(aiItem, aiItemAfterReset)).IsTrue();
                    await Assert.That(ThemeBrushes.IconCategoryAi.Color)
                        .IsNotEqualTo(Avalonia.Media.Color.Parse("#AABBCC"));

                    var invalidImported = await model.ImportCustomThemeJsonAsync("{\"basePalette\":\"Custom\"}").ConfigureAwait(true);
                    await Assert.That(invalidImported).IsFalse();

                    var imported = await model.ImportCustomThemeJsonAsync(exportedJson).ConfigureAwait(true);
                    await Assert.That(imported).IsTrue();
                    await Assert.That(ThemeBrushes.IconCategoryAi.Color)
                        .IsEqualTo(Avalonia.Media.Color.Parse("#AABBCC"));

                    await model.StopAsync().ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                    Avalonia.Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
                    DesktopThemePalettes.Apply(Avalonia.Application.Current!, AppearancePalette.Slate);
                    Dispatcher.UIThread.RunJobs();
                }

                return true;
            }, CancellationToken.None).ConfigureAwait(false);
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
    [NotInParallel("DesktopHeadless")]
    public async Task SemanticIconCategoriesCoverWorkflowStagesActionsAndBrandsAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var expectedStageKinds = new (TaskWorkflowStageKind Kind, Avalonia.Media.IBrush KindBrush, Avalonia.Media.IBrush RoleBrush)[]
            {
                (TaskWorkflowStageKind.Validation, ThemeBrushes.IconCategoryAi, ThemeBrushes.IconCategoryAi),
                (TaskWorkflowStageKind.Planning, ThemeBrushes.IconCategoryAi, ThemeBrushes.IconCategoryAi),
                (TaskWorkflowStageKind.AcceptanceTest, ThemeBrushes.IconCategoryDanger, ThemeBrushes.IconCategoryCode),
                (TaskWorkflowStageKind.Test, ThemeBrushes.IconCategoryDanger, ThemeBrushes.IconCategoryCode),
                (TaskWorkflowStageKind.Implementation, ThemeBrushes.IconCategoryExecution, ThemeBrushes.IconCategoryCode),
                (TaskWorkflowStageKind.Refactoring, ThemeBrushes.IconCategoryCode, ThemeBrushes.IconCategoryCode),
                (TaskWorkflowStageKind.Verification, ThemeBrushes.IconCategoryExecution, ThemeBrushes.IconCategoryExecution),
                (TaskWorkflowStageKind.Review, ThemeBrushes.IconCategoryGit, ThemeBrushes.IconCategoryGit),
                (TaskWorkflowStageKind.Delivery, ThemeBrushes.IconCategoryGit, ThemeBrushes.IconCategoryExecution),
                (TaskWorkflowStageKind.IssueCoordination, ThemeBrushes.IconCategoryGit, ThemeBrushes.IconCategoryAi),
            };
            foreach (var (kind, expectedKindBrush, expectedRoleBrush) in expectedStageKinds)
            {
                var stage = new TaskWorkflowStageItem(new TaskWorkflowStage(
                    1,
                    $"{kind} Stage",
                    kind,
                    []));
                await Assert.That(stage.KindBrush).IsEqualTo(expectedKindBrush);
                await Assert.That(stage.AgentRoleBrush).IsEqualTo(expectedRoleBrush);
            }

            var converter = new TaskDisplayStatusConverter();
            await Assert.That(converter.Convert(
                    TaskDisplayStatus.Backlog,
                    typeof(Avalonia.Media.IBrush),
                    "PrimaryIconBrush",
                    CultureInfo.InvariantCulture))
                .IsEqualTo(ThemeBrushes.IconCategoryExecution);
            await Assert.That(converter.Convert(
                    TaskDisplayStatus.Running,
                    typeof(Avalonia.Media.IBrush),
                    "PrimaryIconBrush",
                    CultureInfo.InvariantCulture))
                .IsEqualTo(ThemeBrushes.IconCategoryWorkspace);
            await Assert.That(converter.Convert(
                    TaskDisplayStatus.NeedsConfirmation,
                    typeof(Avalonia.Media.IBrush),
                    "PrimaryIconBrush",
                    CultureInfo.InvariantCulture))
                .IsEqualTo(ThemeBrushes.IconCategoryAi);

            var logo = new RuntimeBrandLogo() { Runtime = RuntimeKind.Codex, };
            if (!ReferenceEquals(logo.EffectiveBrush, ThemeBrushes.BrandCodex))
            {
                throw new InvalidOperationException("Expected Codex brand brush.");
            }

            logo.Runtime = RuntimeKind.ClaudeCode;
            if (!ReferenceEquals(logo.EffectiveBrush, ThemeBrushes.BrandClaude))
            {
                throw new InvalidOperationException("Expected Claude brand brush.");
            }

            logo.Runtime = RuntimeKind.Gemini;
            if (!ReferenceEquals(logo.EffectiveBrush, ThemeBrushes.BrandGemini))
            {
                throw new InvalidOperationException("Expected Gemini brand brush.");
            }

            logo.Runtime = RuntimeKind.Acp;
            if (!ReferenceEquals(logo.EffectiveBrush, ThemeBrushes.BrandAcp))
            {
                throw new InvalidOperationException("Expected ACP brand brush.");
            }

            logo.IconBrush = ThemeBrushes.StatusNeutral;
            await Assert.That(logo.EffectiveBrush).IsSameReferenceAs(ThemeBrushes.StatusNeutral);

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task StatusDiagramHighlightsOnlyOutgoingAndRoutesWithoutOverlapAsync()
    {
        await Assert.That(TaskStatusDiagramEdges.OutgoingTargets(TaskDisplayStatus.Failed))
            .IsEquivalentTo([TaskDisplayStatus.Queued, TaskDisplayStatus.Paused, TaskDisplayStatus.Cancelled,]);
        await Assert.That(TaskStatusDiagramEdges.OutgoingTargets(TaskDisplayStatus.Blocked))
            .IsEquivalentTo([TaskDisplayStatus.Queued, TaskDisplayStatus.Cancelled,]);
        await Assert.That(TaskStatusDiagramEdges.OutgoingTargets(TaskDisplayStatus.Paused))
            .IsEquivalentTo([TaskDisplayStatus.Queued, TaskDisplayStatus.Blocked, TaskDisplayStatus.Cancelled,]);
        await Assert.That(TaskStatusDiagramEdges.OutgoingTargets(TaskDisplayStatus.Queued))
            .IsEquivalentTo([TaskDisplayStatus.Running, TaskDisplayStatus.Blocked, TaskDisplayStatus.NeedsInput,
                TaskDisplayStatus.Failed, TaskDisplayStatus.Paused, TaskDisplayStatus.Cancelled,]);
        await Assert.That(TaskStatusDiagramEdges.OutgoingTargets(TaskDisplayStatus.NeedsConfirmation))
            .IsEquivalentTo([TaskDisplayStatus.Backlog, TaskDisplayStatus.Queued, TaskDisplayStatus.Cancelled,]);
        await Assert.That(TaskStatusDiagramEdges.OutgoingTargets(TaskDisplayStatus.Running))
            .IsEquivalentTo([TaskDisplayStatus.NeedsInput, TaskDisplayStatus.NeedsConfirmation,
                TaskDisplayStatus.Delivering, TaskDisplayStatus.Failed,
                TaskDisplayStatus.Paused, TaskDisplayStatus.Cancelled,]);
        await Assert.That(TaskStatusDiagramEdges.OutgoingTargets(TaskDisplayStatus.Delivering))
            .IsEquivalentTo([TaskDisplayStatus.Done, TaskDisplayStatus.Running,
                TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Paused, TaskDisplayStatus.Cancelled,]);
        await Assert.That(TaskStatusDiagramEdges.OutgoingTargets(TaskDisplayStatus.Done)).IsEmpty();
        await Assert.That(TaskStatusDiagramEdges.OutgoingTargets(TaskDisplayStatus.Cancelled)).IsEmpty();

        var coreEdges = TaskStatusDiagramEdges.CoreTransitions
            .Select(edge => TaskStatusDiagramEdges.Route(edge.From, edge.To))
            .ToArray();
        AssertNoOverlappingSegments(coreEdges);

        foreach (var status in Enum.GetValues<TaskDisplayStatus>())
        {
            var outgoing = TaskStatusDiagramEdges.OutgoingTargets(status)
                .Select(target => TaskStatusDiagramEdges.Route(status, target))
                .ToArray();
            AssertNoOverlappingSegments(outgoing);
        }

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(() =>
        {
            var diagram = new TaskStatusDiagramView() { CurrentStatus = TaskDisplayStatus.Failed, };
            var canvas = diagram.FindControl<Canvas>("NodeCanvas")!;
            var buttons = canvas.Children.OfType<Button>().ToDictionary(button => (TaskDisplayStatus)button.Tag!);

            if (!buttons[TaskDisplayStatus.Failed].Classes.Contains("active")
                || !buttons[TaskDisplayStatus.Queued].Classes.Contains("reachable")
                || !buttons[TaskDisplayStatus.Paused].Classes.Contains("reachable")
                || !buttons[TaskDisplayStatus.Cancelled].Classes.Contains("reachable")
                || buttons[TaskDisplayStatus.Running].Classes.Contains("reachable"))
            {
                throw new InvalidOperationException("Reachable outgoing nodes were not marked cleanly.");
            }

            return Task.FromResult(true);
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task ReviewDiagramUpdatesCountsAndResetsPinnedStatusWhenCurrentChangesAsync()
    {
        await Assert.That(ReviewStatusDiagramEdges.OutgoingTargets(ReviewExecutionStatus.Running))
            .IsEquivalentTo([ReviewExecutionStatus.ReadyForTriage, ReviewExecutionStatus.Paused,
                ReviewExecutionStatus.Failed, ReviewExecutionStatus.Cancelled, ReviewExecutionStatus.Queued,]);
        await Assert.That(ReviewStatusDiagramEdges.OutgoingTargets(ReviewExecutionStatus.ReadyForTriage))
            .IsEquivalentTo([ReviewExecutionStatus.Publishing, ReviewExecutionStatus.Queued, ReviewExecutionStatus.Cancelled,]);
        await Assert.That(ReviewStatusDiagramEdges.OutgoingTargets(ReviewExecutionStatus.Publishing))
            .IsEquivalentTo([ReviewExecutionStatus.Published, ReviewExecutionStatus.Failed,]);
        AssertNoOverlappingSegments(ReviewStatusDiagramEdges.CoreTransitions
            .Select(edge => ReviewStatusDiagramEdges.Route(edge.From, edge.To)).ToArray());
        foreach (var status in Enum.GetValues<ReviewExecutionStatus>())
        {
            var outgoing = ReviewStatusDiagramEdges.OutgoingTargets(status)
                .Select(target => ReviewStatusDiagramEdges.Route(status, target)).ToArray();
            await Assert.That(outgoing).IsNotEmpty();
            AssertNoOverlappingSegments(outgoing);
        }

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var diagram = new ReviewStatusDiagramView()
            {
                CurrentStatus = ReviewExecutionStatus.Queued,
                StatusCounts = [new(ReviewExecutionStatus.Failed, 3),],
            };
            var buttons = diagram.FindControl<Canvas>("NodeCanvas")!.Children.OfType<Button>()
                .ToDictionary(button => (ReviewExecutionStatus)button.Tag!);
            var failed = buttons[ReviewExecutionStatus.Failed];
            var badge = ((Grid)failed.Content!).Children.OfType<Border>().Single();
            await Assert.That(badge.IsVisible).IsTrue();
            await Assert.That(((TextBlock)badge.Child!).Text).IsEqualTo("3");
            failed.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Assert.That(failed.Classes.Contains("active")).IsTrue();
            var edges = diagram.FindControl<ReviewStatusDiagramEdges>("DiagramEdges")!;
            await Assert.That(edges.HighlightedStatus).IsEqualTo(ReviewExecutionStatus.Failed);
            await Assert.That(buttons[ReviewExecutionStatus.Queued].Classes.Contains("reachable")).IsTrue();
            await Assert.That(buttons[ReviewExecutionStatus.Publishing].Classes.Contains("reachable")).IsFalse();

            diagram.StatusCounts = [];
            await Assert.That(badge.IsVisible).IsFalse();
            await Assert.That(failed.Classes.Contains("active")).IsTrue();
            failed.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Assert.That(buttons[ReviewExecutionStatus.Queued].Classes.Contains("active")).IsTrue();

            failed.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            diagram.CurrentStatus = ReviewExecutionStatus.Running;
            await Assert.That(failed.Classes.Contains("active")).IsFalse();
            await Assert.That(buttons[ReviewExecutionStatus.Running].Classes.Contains("active")).IsTrue();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static void AssertNoOverlappingSegments(IReadOnlyList<IReadOnlyList<Avalonia.Point>> routes)
    {
        var segments = routes.SelectMany(route => Enumerable.Range(0, route.Count - 1)
            .Select(index => (Start: route[index], End: route[index + 1], Route: route))).ToArray();

        for (var i = 0; i < segments.Length; i++)
        {
            for (var j = i + 1; j < segments.Length; j++)
            {
                var a = segments[i];
                var b = segments[j];
                if (ReferenceEquals(a.Route, b.Route))
                {
                    continue;
                }

                var aHorizontal = Math.Abs(a.Start.Y - a.End.Y) < 0.1;
                var bHorizontal = Math.Abs(b.Start.Y - b.End.Y) < 0.1;
                if (aHorizontal && bHorizontal && Math.Abs(a.Start.Y - b.Start.Y) < 0.1)
                {
                    var minA = Math.Min(a.Start.X, a.End.X);
                    var maxA = Math.Max(a.Start.X, a.End.X);
                    var minB = Math.Min(b.Start.X, b.End.X);
                    var maxB = Math.Max(b.Start.X, b.End.X);
                    if (Math.Min(maxA, maxB) - Math.Max(minA, minB) > 0.1)
                    {
                        throw new InvalidOperationException($"Horizontal segment overlap at Y={a.Start.Y}.");
                    }
                }
                else if (!aHorizontal && !bHorizontal && Math.Abs(a.Start.X - b.Start.X) < 0.1)
                {
                    var minA = Math.Min(a.Start.Y, a.End.Y);
                    var maxA = Math.Max(a.Start.Y, a.End.Y);
                    var minB = Math.Min(b.Start.Y, b.End.Y);
                    var maxB = Math.Max(b.Start.Y, b.End.Y);
                    if (Math.Min(maxA, maxB) - Math.Max(minA, minB) > 0.1)
                    {
                        throw new InvalidOperationException($"Vertical segment overlap at X={a.Start.X}.");
                    }
                }
            }
        }
    }

    private static readonly Regex _localizedResourceRegex = new(@"\bLoc\.[A-Za-z0-9_.]+", RegexOptions.Compiled);

    private static readonly Regex _placeholderRegex = new(@"\{\{[^}]+\}\}", RegexOptions.Compiled);

    private static string[] ExtractPlaceholders(string value)
    {
        return _placeholderRegex.Matches(value)
            .Select(match => match.Value)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static IEnumerable<KeyValuePair<string, string>> Flatten(JsonObject node, string prefix = "")
    {
        foreach (var property in node)
        {
            var key = string.IsNullOrEmpty(prefix) ? property.Key : $"{prefix}.{property.Key}";
            if (property.Value is JsonObject child)
            {
                foreach (var nested in Flatten(child, key))
                {
                    yield return nested;
                }
            }
            else if (property.Value is JsonValue value)
            {
                yield return new(key, value.ToString());
            }
        }
    }
}