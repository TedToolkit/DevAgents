using Avalonia.Controls;
using Avalonia.Threading;

using TedToolkit.DevAgents.Desktop;

namespace TedToolkit.DevAgents.Tests;

internal sealed class WorkspaceDesktopTests
{
    [Test]
    public async Task RegisteredProjectExposesRealIssueAndSetupTabsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var session = DesktopHeadlessAppBuilder.Session;
        await session.Dispatch(async () =>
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
        }, CancellationToken.None).ConfigureAwait(false);
    }
}