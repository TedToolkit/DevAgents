using System.Globalization;
using System.Text.Json.Nodes;

using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using SukiUI;

using TedToolkit.DevAgents.Application.Agents;
using TedToolkit.DevAgents.Application.Appearance;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.EngineeringTools;
using TedToolkit.DevAgents.Application.Issues;
using TedToolkit.DevAgents.Application.Repositories;
using TedToolkit.DevAgents.Application.Runtimes;
using TedToolkit.DevAgents.Desktop;
using TedToolkit.DevAgents.Infrastructure.Appearance;
using TedToolkit.Localizations;

namespace TedToolkit.DevAgents.Tests;

internal sealed class DesktopAppearanceTests
{
    [Test]
    public async Task AppearanceTabExposesSelectorsSwitchesImmediatelyAndPersistsAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-appearance-{Guid.NewGuid():N}");
        var path = Path.Combine(root, "appearance.json");
        try
        {
            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                var previousCulture = LocalizationSettings.Culture;
                var previousTheme = Avalonia.Application.Current?.RequestedThemeVariant;
                try
                {
                    var store = new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(path));
                    var cultureProvider = new MutableCultureProvider("en-US");
                    using var appearance = new AppearanceService(store, cultureProvider);
                    var runtimeFixture = new RuntimeFixture();
                    using var runtime = new RuntimeService(runtimeFixture, runtimeFixture,
                        new RuntimeTestClock(RuntimeFixture.ObservedAt));
                    var agents = new AgentWorkflow(runtimeFixture, runtime);
                    var repositories = new RepositoryCatalog([]);
                    var tools = new EngineeringToolsService(new StubPassenger());
                    using var workspace = new TedToolkit.DevAgents.Application.Workspaces.WorkspaceService(
                        new TedToolkit.DevAgents.Infrastructure.Workspaces.WorkspaceManifestStore(),
                        new TedToolkit.DevAgents.Infrastructure.Workspaces.HostCredentialStore(),
                        new TedToolkit.DevAgents.Infrastructure.Workspaces.GitHubProjectProvider(),
                        new TedToolkit.DevAgents.Infrastructure.Workspaces.GitCheckoutInspector(),
                        new TedToolkit.DevAgents.Infrastructure.Workspaces.WorkspaceHistoryStore());

                    var model = new WorkspaceViewModel(agents, repositories, new IssueWorkflow(agents, repositories),
                        runtime, tools, workspace, appearance);
                    var settings = new RuntimeSettingsView() { DataContext = model, };
                    var window = new Window() { Content = settings, };
                    window.Show();
                    Dispatcher.UIThread.RunJobs();

                    try
                    {
                        var tabs = settings.FindControl<TabControl>("SettingsTabs")!;
                        tabs.SelectedIndex = 2;
                        Dispatcher.UIThread.RunJobs();

                        var languageSelector = settings.FindControl<ComboBox>("LanguageSelector")!;
                        var themeSelector = settings.FindControl<ComboBox>("ThemeSelector")!;
                        await Assert.That(languageSelector.ItemCount).IsEqualTo(3);
                        await Assert.That(themeSelector.ItemCount).IsEqualTo(3);
                        await Assert.That(model.Browser.SelectedIssueStateFilter).IsNotNull();
                        await Assert.That(model.Browser.SelectedIssueStateFilter!.Label).IsEqualTo("All states");
                        await Assert.That(model.Browser.SelectedAssigneeMode).IsNotNull();
                        await Assert.That(model.Browser.SelectedAssigneeMode!.Label).IsEqualTo("Connected account");

                        var appearanceTab = (TabItem)tabs.Items[2]!;
                        var appearanceTexts = ((Control)appearanceTab.Content!).GetVisualDescendants()
                            .OfType<TextBlock>()
                            .Select(text => text.Text)
                            .ToArray();
                        await Assert.That(appearanceTexts).DoesNotContain("Unavailable");

                        themeSelector.SelectedIndex = 2;
                        await Task.Delay(50).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        await Assert.That(Avalonia.Application.Current!.RequestedThemeVariant).IsEqualTo(ThemeVariant.Dark);

                        themeSelector.SelectedIndex = 1;
                        await Task.Delay(50).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        await Assert.That(Avalonia.Application.Current!.RequestedThemeVariant).IsEqualTo(ThemeVariant.Light);

                        themeSelector.SelectedIndex = 0;
                        await Task.Delay(50).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        await Assert.That(Avalonia.Application.Current!.RequestedThemeVariant).IsEqualTo(ThemeVariant.Default);

                        languageSelector.SelectedIndex = 2;
                        await Task.Delay(50).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        await Assert.That(LocalizationSettings.Culture).IsEqualTo("zh-CN");
                        await Assert.That(Avalonia.Application.Current!.Styles.OfType<SukiTheme>().First().Locale).IsEqualTo("zh-CN");
                        await Assert.That(settings.FindControl<TextBlock>("AppearanceHeading")!.Text).IsEqualTo("外观");
                        await Assert.That(settings.FindControl<TextBlock>("PassengerAvailability")!.Text).IsEqualTo("可用");
                        await Assert.That(model.RunStatus).IsEqualTo("空闲");
                        await Assert.That(model.RepositoryStatus).IsEqualTo("尚未检查仓库。");
                        await Assert.That(model.Browser.IssueStateFilters[0].Label).IsEqualTo("全部状态");
                        await Assert.That(model.Browser.SelectedIssueStateFilter!.Label).IsEqualTo("全部状态");
                        await Assert.That(model.LanguageOptions[0].Label).IsEqualTo("跟随系统");
                        await Assert.That(model.LanguageOptions[1].Label).IsEqualTo("English");
                        await Assert.That(model.LanguageOptions[2].Label).IsEqualTo("简体中文");
                        await Assert.That(model.ThemeOptions[1].Label).IsEqualTo("浅色");
                        await Assert.That(model.ThemeOptions[2].Label).IsEqualTo("深色");

                        var welcomeView = new WorkspaceWelcomeView() { DataContext = model.Browser, };
                        var welcomeWindow = new Window() { Content = welcomeView, };
                        welcomeWindow.Show();
                        Dispatcher.UIThread.RunJobs();
                        try
                        {
                            var welcomeTexts = welcomeView.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
                            await Assert.That(welcomeTexts).Contains("打开文件夹");

                            languageSelector.SelectedIndex = 1;
                            await Task.Delay(50).ConfigureAwait(true);
                            Dispatcher.UIThread.RunJobs();
                            await Assert.That(LocalizationSettings.Culture).IsEqualTo("en-US");
                            await Assert.That(Avalonia.Application.Current!.Styles.OfType<SukiTheme>().First().Locale).IsEqualTo("en-US");
                            await Assert.That(settings.FindControl<TextBlock>("AppearanceHeading")!.Text).IsEqualTo("Appearance");
                            await Assert.That(model.Browser.SelectedIssueStateFilter!.Label).IsEqualTo("All states");
                            welcomeTexts = welcomeView.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
                            await Assert.That(welcomeTexts).Contains("Open Folder");
                        }
                        finally
                        {
                            welcomeWindow.Close();
                        }

                        cultureProvider.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
                        languageSelector.SelectedIndex = 0;
                        await Task.Delay(50).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        await Assert.That(LocalizationSettings.Culture).IsEqualTo("zh-CN");
                        await Assert.That(settings.FindControl<TextBlock>("AppearanceHeading")!.Text).IsEqualTo("外观");

                        cultureProvider.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
                        languageSelector.SelectedIndex = 2;
                        await Task.Delay(50).ConfigureAwait(true);
                        languageSelector.SelectedIndex = 0;
                        await Task.Delay(50).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
                        await Assert.That(LocalizationSettings.Culture).IsEqualTo("en-US");
                        await Assert.That(settings.FindControl<TextBlock>("AppearanceHeading")!.Text).IsEqualTo("Appearance");

                        languageSelector.SelectedIndex = 2;
                        themeSelector.SelectedIndex = 2;
                        await Task.Delay(50).ConfigureAwait(true);
                        Dispatcher.UIThread.RunJobs();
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
                        .IsEqualTo(new AppearancePreference(AppearanceLanguage.SimplifiedChinese, AppearanceTheme.Dark));
                    await Assert.That(reopenedAppearance.State.ResolvedCulture).IsEqualTo("zh-CN");
                    return true;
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
        while (!File.Exists(Path.Combine(root.FullName, "TedToolkit.DevAgents.slnx")))
        {
            root = root.Parent ?? throw new DirectoryNotFoundException("Repository root not found.");
        }

        var localizationsDirectory = Path.Combine(root.FullName, "src", "TedToolkit.DevAgents.Desktop", "Localizations");
        var baseJson = JsonNode.Parse(await File.ReadAllTextAsync(
            Path.Combine(localizationsDirectory, "Localization.json")).ConfigureAwait(false))!.AsObject();
        var zhJson = JsonNode.Parse(await File.ReadAllTextAsync(
            Path.Combine(localizationsDirectory, "Localization.zh-CN.json")).ConfigureAwait(false))!.AsObject();

        var baseKeys = Flatten(baseJson).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var zhKeys = Flatten(zhJson).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

        await Assert.That(baseKeys.Count).IsGreaterThan(0);
        foreach (var pair in baseKeys)
        {
            await Assert.That(zhKeys.ContainsKey(pair.Key)).IsTrue();
            await Assert.That(string.IsNullOrWhiteSpace(zhKeys[pair.Key])).IsFalse();
        }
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

    private sealed class MutableCultureProvider(string culture) : ISystemCultureProvider
    {
        public CultureInfo CurrentUICulture { get; set; } = CultureInfo.GetCultureInfo(culture);
    }

    private sealed class StubPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }
}