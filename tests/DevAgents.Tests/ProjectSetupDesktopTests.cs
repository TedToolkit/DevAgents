// -----------------------------------------------------------------------
// <copyright file="ProjectSetupDesktopTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class ProjectSetupDesktopTests
{
    [Test]
    public async Task SetupTabDisplaysReadOnlyDefaultBranchAndPersistsCategorizedRulesAsync()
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
                model.SelectedProjectTab = 4;
                Dispatcher.UIThread.RunJobs();

                var setupView = browser.GetVisualDescendants().OfType<ProjectSetupView>().Single();
                var branchLink = setupView.FindControl<Button>("SetupDefaultBranchLink")!;
                var previewMarkdown = setupView.FindControl<MarkdownDocumentView>("ContextMapPreviewMarkdown")!;

                await Assert.That(model.DefaultBranchName).IsEqualTo("main");
                await Assert.That(branchLink.IsVisible).IsTrue();
                await Assert.That(model.DefaultBranchUrl?.AbsoluteUri).IsEqualTo("https://github.com/owner/repo/tree/main");
                await Assert.That(model.SetupCategories.Count).IsEqualTo(6);
                await Assert.That(setupView.FindControl<Expander>("OtherContextExpander")).IsNull();
                await Assert.That(setupView.FindControl<Button>("SaveSetupButton")).IsNull();
                await Assert.That(setupView.FindControl<Button>("AutoDetectSetupButton")).IsNull();
                var allCompactInputs = setupView.GetVisualDescendants().OfType<TextBox>()
                    .All(box => double.IsNaN(box.MinHeight) || box.MinHeight < 64);
                await Assert.That(allCompactInputs).IsTrue();

                model.VerificationScriptPath = "build/verify.ps1";
                model.SetupCategories[0].PatternsText = "/README.md\ndocs/product/**";

                await model.CommitProjectSetupAsync().ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.VerificationScriptIsFound).IsTrue();
                await Assert.That(model.SetupCategories[0].Matches.Count).IsEqualTo(2);
                await Assert.That(model.SetupCategories[0].MatchCountText).IsEqualTo("2");
                await Assert.That(model.SetupContextMapPreview).Contains("Fixture Repository");
                await Assert.That(previewMarkdown.Markdown).Contains("Fixture Repository");
                await Assert.That(model.SetupStatusMessage).IsEqualTo("");

                var store = new RepositoryLocalProjectSetupStore();
                var persisted = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(true);
                await Assert.That(persisted).IsNotNull();
                await Assert.That(persisted!.VerificationScript).IsEqualTo("build/verify.ps1");
                await Assert.That(persisted.Product.SequenceEqual(["/README.md", "docs/product/**",])).IsTrue();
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
}