// -----------------------------------------------------------------------
// <copyright file="DesktopBuildTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Services;
#if DEBUG
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
#endif

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.Tests;

internal sealed class DesktopBuildTests
{
    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task DesktopConfigurationSelectsInstanceAndDataPolicyAsync()
    {
        var first = DevAgentsComposition.CreateDesktop();
        await using var lifetime = first.ConfigureAwait(false);
#if DEBUG
        var second = DevAgentsComposition.CreateDesktop();
        await using var otherLifetime = second.ConfigureAwait(false);
        await Assert.That(first.GetService<ISingleInstanceCoordinator>()).IsNull();
        await Assert.That(first.GetService<IApplicationUpdateService>()).IsNull();
        await Assert.That(first.GetService<INotificationService>()).IsNull();
        var workspace = first.GetRequiredService<IWorkspaceService>();
        var project = workspace.State.Projects.Single().Registration;
        var tasks = first.GetRequiredService<ITaskService>();
        await Assert.That(tasks.IsPreview).IsTrue();
        var sample = await tasks.ReadAsync(project.Identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(sample.Tasks.Count).IsGreaterThan(0);
        var chat = first.GetRequiredService<IChatService>();
        var initial = await chat.ReadAggregateAsync(new(), CancellationToken.None).ConfigureAwait(false);
        var changed = await chat.SendAggregateAsync(new(), "First window only", CancellationToken.None).ConfigureAwait(false);
        var isolated = await second.GetRequiredService<IChatService>()
            .ReadAggregateAsync(new(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(changed.Messages.Count).IsEqualTo(initial.Messages.Count + 1);
        await Assert.That(isolated.Messages.Count).IsEqualTo(initial.Messages.Count);
        var other = second.GetRequiredService<IWorkspaceService>();
        await workspace.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(workspace.State.Root).IsNull();
        await Assert.That(other.State.Projects.Single().Registration.Identity).IsEqualTo(project.Identity);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = second.GetRequiredService<WorkspaceViewModel>();
            var window = new MainWindow() { DataContext = model, };
            using var tray = new DesktopTrayController(null, null, window, model, allowPlatformTray: false);
            await Assert.That(window.Title).Contains("Debug");
            await Assert.That(window.Icon).IsNotNull();
            await Assert.That(tray.TooltipText).Contains("Debug");
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
#else
        await Assert.That(first.GetRequiredService<ISingleInstanceCoordinator>()).IsNotNull();
        await Assert.That(first.GetRequiredService<ITaskService>().IsPreview).IsFalse();
        await Assert.That(first.GetRequiredService<IApplicationUpdateService>()).IsNotNull();
#endif
    }
}