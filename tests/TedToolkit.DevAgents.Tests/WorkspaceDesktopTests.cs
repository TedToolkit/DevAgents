using System.Globalization;

using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using TedToolkit.DevAgents.Application.Agents;
using TedToolkit.DevAgents.Application.Appearance;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;
using TedToolkit.DevAgents.Application.EngineeringTools;
using TedToolkit.DevAgents.Application.Issues;
using TedToolkit.DevAgents.Application.Repositories;
using TedToolkit.DevAgents.Application.Runtimes;
using TedToolkit.DevAgents.Desktop;
using TedToolkit.Localizations;

namespace TedToolkit.DevAgents.Tests;

internal sealed class WorkspaceDesktopTests
{
    [Test]
    public async Task RegisteredProjectExposesRealIssueAndSetupTabsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            var browser = new WorkspaceBrowserView() { DataContext = model, };
            var window = new Window() { Content = browser, };
            window.Show();
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                model.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Title).IsEqualTo(Path.GetFileName(fixture.Root));
                await Assert.That(model.Groups.Count).IsEqualTo(1);
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(1);
                await Assert.That(model.VisibleIssues[0].Issue.Title).IsEqualTo("Work");
                await Assert.That(browser.FindControl<TabControl>("ProjectTabs")!.Items.Count).IsEqualTo(5);
                await Assert.That(browser.FindControl<ListBox>("IssueList")!.ItemCount).IsEqualTo(1);
                model.Search = "missing";
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(0);
            }
            finally
            {
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task WelcomeHidesProjectOperationsUntilFolderOpensAsync()
    {
        using var fixture = new WorkspaceFixture() { DiscoverCheckout = true, };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var previousCulture = LocalizationSettings.Culture;
            var previousTheme = Avalonia.Application.Current?.RequestedThemeVariant;
            var runtimeFixture = new RuntimeFixture();
            using var runtime = new RuntimeService(runtimeFixture, runtimeFixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
            using var appearance = new AppearanceService(new MemoryAppearanceStore(), new FixedCultureProvider("en-US"));
            var agents = new AgentWorkflow(runtimeFixture, runtime);
            var repositories = new RepositoryCatalog([]);
            var tools = new EngineeringToolsService(new StubPassenger());
            var model = new WorkspaceViewModel(agents, repositories, new IssueWorkflow(agents, repositories),
                runtime, tools, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                var welcome = window.FindControl<ContentControl>("WelcomeSurface")!;
                var work = window.FindControl<Grid>("OpenWorkspaceSurface")!;
                await Assert.That(welcome.IsVisible).IsTrue();
                await Assert.That(work.IsVisible).IsFalse();
                var recentPanel = window.GetVisualDescendants().OfType<WorkspaceWelcomeView>().Single()
                    .FindControl<Border>("RecentPanel")!;
                await Assert.That(recentPanel.IsVisible).IsFalse();

                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(welcome.IsVisible).IsFalse();
                await Assert.That(work.IsVisible).IsTrue();
                await Assert.That(model.Browser.HasSelection).IsTrue();
                await Assert.That(model.Browser.HasProject).IsFalse();
                var browser = window.GetVisualDescendants().OfType<WorkspaceBrowserView>().Single();
                await Assert.That(browser.FindControl<Border>("ProjectLinkPanel")!.IsVisible).IsTrue();
                await Assert.That(browser.FindControl<TabControl>("ProjectTabs")!.IsVisible).IsFalse();
                await Assert.That(model.Browser.CanUseActiveContext).IsFalse();
                await Assert.That(window.Title).IsEqualTo("");

                model.OpenReviewsCommand.Execute(null);
                await Assert.That(model.ShowReviews).IsTrue();
                await model.Browser.CloseWorkspaceCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.ShowReviews).IsFalse();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(welcome.IsVisible).IsTrue();
                await Assert.That(work.IsVisible).IsFalse();
                await Assert.That(recentPanel.IsVisible).IsTrue();
                model.Browser.RecentSearch = "no matching workspace";
                await Assert.That(recentPanel.IsVisible).IsTrue();
                await Assert.That(model.Browser.VisibleRecentWorkspaces.Count).IsEqualTo(0);
                await model.Browser.ForgetRecentCommand.ExecuteAsync(model.Browser.RecentWorkspaces.Single()).ConfigureAwait(true);
                await Assert.That(recentPanel.IsVisible).IsFalse();
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                return true;
            }
            finally
            {
                LocalizationSettings.Culture = previousCulture;
                DesktopLocalizationResources.Apply(Avalonia.Application.Current);
                if (Avalonia.Application.Current is { } application && previousTheme is not null)
                {
                    application.RequestedThemeVariant = previousTheme;
                }
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task LateChatResponseDoesNotPopulateAnotherWorkspaceAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var next = Path.Combine(fixture.Root, "next");
        Directory.CreateDirectory(next);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var previousCulture = LocalizationSettings.Culture;
            var previousTheme = Avalonia.Application.Current?.RequestedThemeVariant;
            try
            {
                var runtimeFixture = new RuntimeFixture();
                using var runtime = new RuntimeService(runtimeFixture, runtimeFixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
                using var appearance = new AppearanceService(new MemoryAppearanceStore(), new FixedCultureProvider("en-US"));
                var delayed = new DelayedAgent();
                var repositories = new RepositoryCatalog([]);
                var tools = new EngineeringToolsService(new StubPassenger());
                var issueWorkflow = new IssueWorkflow(new AgentWorkflow(runtimeFixture, runtime), repositories);
                var model = new WorkspaceViewModel(delayed, repositories, issueWorkflow,
                    runtime, tools, fixture.Service, appearance);
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Prompt = "Original workspace analysis";
                var run = model.AnalyzeCommand.ExecuteAsync(null);
                await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                await model.Browser.OpenFolderAsync(next).ConfigureAwait(true);
                delayed.Result.SetResult(new(RuntimeKind.Codex, null, null, null, null, AgentRunStatus.Completed,
                    false, "Old workspace result", [], null));
                await run.ConfigureAwait(true);
                await Assert.That(model.Output).IsEqualTo("");
                await Assert.That(model.Prompt).IsEqualTo("");
                return true;
            }
            finally
            {
                LocalizationSettings.Culture = previousCulture;
                DesktopLocalizationResources.Apply(Avalonia.Application.Current);
                if (Avalonia.Application.Current is { } application && previousTheme is not null)
                {
                    application.RequestedThemeVariant = previousTheme;
                }
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class DelayedAgent : IAgentService
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<AgentRunResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<AgentRunResult> AnalyzeAsync(string workingDirectory, string prompt, IProgress<AgentRunEvent>? progress,
            CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            return Result.Task;
        }
    }

    private sealed class StubPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }

    private sealed class MemoryAppearanceStore : IAppearancePreferenceStore
    {
        private AppearancePreference _preference = new();

        public AppearancePreference Read()
        {
            return _preference;
        }

        public void Write(AppearancePreference preference)
        {
            _preference = preference;
        }
    }

    private sealed class FixedCultureProvider(string culture) : ISystemCultureProvider
    {
        public CultureInfo CurrentUICulture { get; } = CultureInfo.GetCultureInfo(culture);
    }
}