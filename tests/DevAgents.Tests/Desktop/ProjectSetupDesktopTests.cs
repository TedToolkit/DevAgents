// -----------------------------------------------------------------------
// <copyright file="ProjectSetupDesktopTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Logging.Abstractions;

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
                var verificationPromptInput = setupView.FindControl<TextBox>("VerificationPromptInput")!;
                var helpButton = setupView.FindControl<Button>("RepositoryContextHelpButton")!;
                var previewMarkdown = setupView.FindControl<MarkdownDocumentView>("ContextMapPreviewMarkdown")!;

                await Assert.That(model.DefaultBranchName).IsEqualTo("main");
                await Assert.That(branchLink.IsVisible).IsTrue();
                await Assert.That(verificationPromptInput.IsVisible).IsTrue();
                await Assert.That(helpButton.IsVisible).IsTrue();
                await Assert.That(helpButton.Flyout).IsNotNull();
                await Assert.That(model.DefaultBranchUrl?.AbsoluteUri).IsEqualTo("https://github.com/owner/repo/tree/main");
                await Assert.That(model.SetupCategories.Count).IsEqualTo(7);
                await Assert.That(model.SetupCategories.Any(item => item.Category == ProjectContextCategory.Issues)).IsTrue();
                await Assert.That(setupView.FindControl<Expander>("OtherContextExpander")).IsNull();
                await Assert.That(setupView.FindControl<Expander>("ContextMapPreviewExpander")).IsNull();
                await Assert.That(previewMarkdown.IsVisible).IsTrue();
                await Assert.That(setupView.FindControl<Button>("SaveSetupButton")).IsNull();
                await Assert.That(setupView.FindControl<Button>("AutoDetectSetupButton")).IsNull();
                var allCompactInputs = setupView.GetVisualDescendants().OfType<TextBox>()
                    .All(box => double.IsNaN(box.MinHeight) || box.MinHeight < 64);
                await Assert.That(allCompactInputs).IsTrue();

                model.VerificationScriptPath = "build/verify.ps1";
                model.VerificationPrompt = "Run `-Fast` locally.";
                model.SetupCategories[0].PatternsText = "/README.md\ndocs/product/**";
                model.SetupCategories[0].PromptText = "Keep **MVP** scope tight.";

                await model.CommitProjectSetupAsync().ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.VerificationScriptStatusText).IsEqualTo(DevAgents.Desktop.Localization.Setup.ScriptFound);
                await Assert.That(model.SetupCategories[0].Matches.Count).IsEqualTo(2);
                await Assert.That(model.SetupCategories[0].MatchCountText).IsEqualTo("2");
                await Assert.That(model.SetupContextMapPreview).Contains("Fixture Repository");
                await Assert.That(model.SetupContextMapPreview).Contains("> Run `-Fast` locally.");
                await Assert.That(model.SetupContextMapPreview).Contains("> Keep **MVP** scope tight.");
                await Assert.That(previewMarkdown.Markdown).Contains("Fixture Repository");
                await Assert.That(previewMarkdown.Markdown).Contains("> Keep **MVP** scope tight.");
                await Assert.That(model.SetupStatusMessage).IsEqualTo("");

                var store = new RepositoryLocalProjectSetupStore();
                var persisted = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(true);
                await Assert.That(persisted).IsNotNull();
                await Assert.That(persisted!.VerificationScript).IsEqualTo("build/verify.ps1");
                await Assert.That(persisted.VerificationPrompt).IsEqualTo("Run `-Fast` locally.");
                await Assert.That(persisted.Product.SequenceEqual(["/README.md", "docs/product/**",])).IsTrue();
                await Assert.That(persisted.ProductPrompt).IsEqualTo("Keep **MVP** scope tight.");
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
    public async Task SetupViewModelUpdatesWhenPreviewOrMatchTitlesChangeWithSameDigestAsync()
    {
        using var fixture = new WorkspaceFixture();
        using var cache = new WorkspaceCacheStore(Path.Combine(fixture.Root, "cache"));
        var setupStore = new RepositoryLocalProjectSetupStore();

        ProjectRegistration registration;
        Guid credentialId;
        ProjectSetupObservation freshSetup;
        using (var service = new WorkspaceService(fixture.Store, fixture, [fixture,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore, cache, setupStore: setupStore))
        {
            await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
            await service.ConnectAsync("token", false, null, CancellationToken.None).ConfigureAwait(false);
            var connectionId = service.State.Connections.Single().Connection.Id;
            await service.RegisterAsync(fixture.Checkout, "origin", connectionId, false, CancellationToken.None)
                .ConfigureAwait(false);
            var project = service.State.Projects.Single();
            registration = project.Registration;
            freshSetup = project.Setup!;
            var catalog = await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            credentialId = catalog.Connections.Single().CredentialId;
            await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        }

        var staleCategories = freshSetup.Categories
            .Select(category => category with
            {
                Matches = category.Matches
                    .Select(match => match with { Title = "ÕÀÑõ¢£", })
                    .ToArray(),
            })
            .ToArray();
        var staleSetup = freshSetup with
        {
            Categories = staleCategories,
            ContextMapPreview = "Repository Context Map (Branch: main)\n\n- `README.md` — ÕÀÑõ¢£",
        };
        var cachedBefore = await cache.ReadAsync(fixture.Checkout, registration, credentialId, CancellationToken.None)
            .ConfigureAwait(false);
        await cache.WriteAsync(fixture.Checkout, registration, credentialId,
            cachedBefore! with { Setup = staleSetup, }, CancellationToken.None).ConfigureAwait(false);

        using var serviceAfter = new WorkspaceService(fixture.Store, fixture, [fixture,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore, cache, setupStore: setupStore);
        await serviceAfter.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(serviceAfter);
            var browser = new WorkspaceBrowserView() { DataContext = model, };
            var window = new Window() { Content = browser, };
            window.Show();
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                model.SelectProjectCommand.Execute(serviceAfter.State.Projects.Single());
                model.SelectedProjectTab = 4;
                Dispatcher.UIThread.RunJobs();

                await serviceAfter.RefreshAsync(registration.Identity, CancellationToken.None).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.SetupContextMapPreview).IsEqualTo(freshSetup.ContextMapPreview);
                await Assert.That(model.SetupCategories[0].Matches[0].Title).IsEqualTo("Fixture Repository");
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
    public async Task UnavailableBranchShowsNonBlockingDiagnosticAndStillSavesSetupAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        fixture.GuidanceRevisionAvailable = false;
        var identity = fixture.Service.State.Projects.Single().Registration.Identity;
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);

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
                model.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single());
                model.SelectedProjectTab = 4;
                Dispatcher.UIThread.RunJobs();

                var setupView = browser.GetVisualDescendants().OfType<ProjectSetupView>().Single();
                var diagnosticPanel = setupView.FindControl<StackPanel>("SetupBranchDiagnosticPanel")!;
                await Assert.That(model.SetupBranchDiagnostic).IsNotEmpty();
                await Assert.That(diagnosticPanel.IsVisible).IsTrue();

                model.VerificationScriptPath = "build/verify.ps1";
                model.SetupCategories[0].PatternsText = "/README.md";
                await model.CommitProjectSetupAsync().ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var store = new RepositoryLocalProjectSetupStore();
                var persisted = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(true);
                await Assert.That(persisted).IsNotNull();
                await Assert.That(persisted!.VerificationScript).IsEqualTo("build/verify.ps1");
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
    public async Task NonDefaultBranchInheritsDefaultAndBreaksOrRestoresInheritancePerSectionAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.SetupBranches = ["main", "release",];
        fixture.SetupTreePathsByBranch = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["main"] = ["README.md", "build/verify.ps1",],
            ["release"] = ["README.md", "docs/release.md", "build/verify.ps1", "build/verify-release.ps1",],
        };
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
                model.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single());
                model.SelectedProjectTab = 4;
                Dispatcher.UIThread.RunJobs();

                var setupView = browser.GetVisualDescendants().OfType<ProjectSetupView>().Single();
                var verificationInheritButton = setupView.FindControl<Button>("VerificationInheritanceButton")!;

                await Assert.That(model.CanInheritSetup).IsFalse();
                await Assert.That(verificationInheritButton.IsVisible).IsFalse();
                await Assert.That(model.CanEditVerification).IsTrue();
                await Assert.That(model.SetupBranches.Select(item => item.Name).SequenceEqual(["main", "release",])).IsTrue();

                model.VerificationScriptPath = "build/verify.ps1";
                model.SetupCategories[0].PatternsText = "/README.md";
                await model.CommitProjectSetupAsync().ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await model.SwitchSetupBranchAsync("release").ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.SelectedSetupBranch).IsEqualTo("release");
                await Assert.That(model.CanInheritSetup).IsTrue();
                await Assert.That(verificationInheritButton.IsVisible).IsTrue();
                await Assert.That(model.IsVerificationInherited).IsTrue();
                await Assert.That(model.CanEditVerification).IsFalse();
                await Assert.That(model.VerificationScriptPath).IsEqualTo("build/verify.ps1");
                await Assert.That(model.SetupCategories.All(item => item.IsInherited && !item.CanEdit)).IsTrue();

                model.ToggleVerificationInheritanceCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.IsVerificationInherited).IsFalse();
                await Assert.That(model.CanEditVerification).IsTrue();

                model.VerificationScriptPath = "build/verify-release.ps1";
                model.SetupCategories[0].ToggleInheritanceCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.SetupCategories[0].IsInherited).IsFalse();
                await Assert.That(model.SetupCategories[0].CanEdit).IsTrue();

                model.SetupCategories[0].PatternsText = "/README.md\ndocs/release.md";
                await model.CommitProjectSetupAsync().ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var store = new RepositoryLocalProjectSetupStore();
                var persisted = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(true);
                await Assert.That(persisted!.VerificationScript).IsEqualTo("build/verify.ps1");
                await Assert.That(persisted.Product.SequenceEqual(["/README.md",])).IsTrue();
                await Assert.That(persisted.BranchOverrides).IsNotNull();
                await Assert.That(persisted.BranchOverrides!["release"].VerificationScript).IsEqualTo("build/verify-release.ps1");
                await Assert.That(persisted.BranchOverrides["release"].Categories![ProjectContextCategory.Product].Patterns
                    .SequenceEqual(["/README.md", "docs/release.md",])).IsTrue();

                model.ToggleVerificationInheritanceCommand.Execute(null);
                model.SetupCategories[0].ToggleInheritanceCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await model.CommitProjectSetupAsync().ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var reverted = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(true);
                await Assert.That(model.VerificationScriptPath).IsEqualTo("build/verify.ps1");
                await Assert.That(reverted!.BranchOverrides).IsNull();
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
    public async Task InFlightNonDefaultBranchRefreshDoesNotOverwriteNewerInheritanceToggleAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.SetupBranches = ["main", "release",];
        fixture.SetupTreePathsByBranch = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["main"] = ["README.md", "build/verify.ps1",],
            ["release"] = ["README.md", "docs/release.md", "build/verify.ps1",],
        };
        await fixture.RegisterAsync().ConfigureAwait(false);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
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
                var project = fixture.Service.State.Projects.Single();
                model.SelectProjectCommand.Execute(project);
                model.SelectedProjectTab = 4;
                Dispatcher.UIThread.RunJobs();

                await model.SwitchSetupBranchAsync("release").ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                fixture.SetupBranchInspectGate = gate;
                await fixture.Service.RefreshAsync(project.Registration.Identity, CancellationToken.None).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await fixture.SetupBranchInspectStarted.Task.ConfigureAwait(true);

                model.SetupCategories[0].ToggleInheritanceCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.SetupCategories[0].IsInherited).IsFalse();

                gate.TrySetResult();
                await Task.Yield();
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.SetupCategories[0].IsInherited).IsFalse();
                await Assert.That(model.SetupCategories[0].CanEdit).IsTrue();

                await model.CommitProjectSetupAsync().ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.SetupCategories[0].IsInherited).IsFalse();

                var store = new RepositoryLocalProjectSetupStore();
                var persisted = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(true);
                await Assert.That(persisted!.BranchOverrides).IsNotNull();
                await Assert.That(persisted.BranchOverrides!["release"].Categories).IsNotNull();
                await Assert.That(persisted.BranchOverrides["release"].Categories!.ContainsKey(ProjectContextCategory.Product))
                    .IsTrue();
            }
            finally
            {
                gate.TrySetResult();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }
}