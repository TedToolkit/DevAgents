// -----------------------------------------------------------------------
// <copyright file="DependencyRegistrationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Agents;
using DevAgents.Application.Appearance;
using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Desktop;
using DevAgents.Application.EntryPoints;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Repositories;
using DevAgents.Application.Runtimes;
using DevAgents.Application.Tasks;
using DevAgents.Application.Updates;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Agents;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DevAgents.Tests;

internal sealed class DependencyRegistrationTests
{
    [Test]
    public async Task BulkOperationsShareOneReservationSetAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"devagents-{Guid.NewGuid():N}", "runtime.json");
        var provider = DevAgentsComposition.Create(new CodexRuntimeOptions("codex"), new RuntimePreferenceStoreOptions(path));
        await using var lifetime = provider.ConfigureAwait(false);
        var service = provider.GetRequiredService<IBulkActionService>();
        await Assert.That(provider.GetRequiredService<IBulkActionService>()).IsSameReferenceAs(service);
    }

    [Test]
    public async Task PreviewCompositionResolvesLocalPreparationAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"devagents-{Guid.NewGuid():N}", "runtime.json");
        var provider = DevAgentsComposition.Create(new CodexRuntimeOptions("codex"), new RuntimePreferenceStoreOptions(path),
            previewTasks: true);
        await using var lifetime = provider.ConfigureAwait(false);
        await Assert.That(provider.GetRequiredService<ITaskService>()).IsTypeOf<SampleTaskService>();
        await Assert.That(provider.GetRequiredService<ITaskService>().IsPreview).IsTrue();
    }

    /// <summary>Resolves the client-facing services and both repository providers from the real composition root.</summary>
    /// <returns><placeholder>A <see cref="Task"/> representing the asynchronous unit test.</placeholder></returns>
    [Test]
    public async Task GeneratedModulesResolveBothRepositoryProvidersAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"devagents-{Guid.NewGuid():N}", "runtime.json");
        var provider = DevAgentsComposition.Create(new CodexRuntimeOptions("codex"), new RuntimePreferenceStoreOptions(path));
        await using var providerLifetime = provider.ConfigureAwait(false);
        await Assert.That(provider.GetRequiredService<ILogger<AgentWorkflow>>().IsEnabled(LogLevel.Information)).IsTrue();
        await Assert.That(provider.GetRequiredService<ILogger<RuntimeService>>().IsEnabled(LogLevel.Information)).IsTrue();
        await Assert.That(provider.GetRequiredService<ILogger<WorkspaceService>>().IsEnabled(LogLevel.Information)).IsTrue();
        await Assert.That(provider.GetRequiredService<ILogger<CodexAgentRuntime>>().IsEnabled(LogLevel.Information)).IsTrue();
        await Assert.That(provider.GetRequiredService<ILogger<Desktop.ViewModels.WorkspaceViewModel>>().IsEnabled(LogLevel.Information))
            .IsTrue();
        var platforms = provider.GetServices<IRepositoryProvider>().Select(repository => repository.Platform).ToArray();

        await Assert.That(platforms).Contains(RepositoryPlatform.GitHub);
        await Assert.That(platforms).Contains(RepositoryPlatform.GitLab);
        await Assert.That(platforms.Length).IsEqualTo(2);
        var projectProviders = provider.GetServices<IProjectProvider>().Select(item => item.Platform).ToArray();
        await Assert.That(projectProviders).Contains(RepositoryPlatform.GitHub);
        await Assert.That(projectProviders).Contains(RepositoryPlatform.GitLab);
        await Assert.That(projectProviders.Length).IsEqualTo(2);
        await Assert.That(provider.GetRequiredService<IAgentService>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IRepositoryService>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IChatService>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<ITaskService>()).IsTypeOf<TaskPreparationService>();
        await Assert.That(provider.GetRequiredService<ITaskService>().IsPreview).IsFalse();
        await Assert.That(provider.GetRequiredService<ITaskRepository>()).IsTypeOf<FileTaskRepository>();
        await Assert.That(provider.GetRequiredService<IManagedIssueRepository>()).IsTypeOf<FileManagedIssueRepository>();
        await Assert.That(provider.GetRequiredService<IRuntimeService>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IProjectObjectResolver>()).IsNotNull();
        await Assert.That(provider.GetRequiredService<IGitHubDeviceAuthClient>().IsConfigured).IsTrue();
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var workspace = provider.GetRequiredService<Desktop.ViewModels.WorkspaceViewModel>();
            await Assert.That(workspace.Browser.HasTaskPreparation).IsTrue();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
        var runtimes = provider.GetServices<IAgentRuntime>().Select(item => item.Kind).ToArray();
        await Assert.That(runtimes).Contains(RuntimeKind.Codex);
        await Assert.That(runtimes).Contains(RuntimeKind.Gemini);
        await Assert.That(runtimes).Contains(RuntimeKind.Acp);
        await Assert.That(runtimes.Length).IsEqualTo(3);
        await Assert.That(provider.GetRequiredService<CommandLineApplication>()).IsNotNull();
        var runtime = provider.GetRequiredService<IRuntimeService>();
        await Assert.That(ReferenceEquals(runtime, provider.GetRequiredService<RuntimeService>())).IsTrue();
        var appearance = provider.GetRequiredService<IAppearanceService>();
        await Assert.That(ReferenceEquals(appearance, provider.GetRequiredService<AppearanceService>())).IsTrue();
        var desktopPreferences = provider.GetRequiredService<IDesktopPreferenceService>();
        await Assert.That(ReferenceEquals(desktopPreferences, provider.GetRequiredService<DesktopPreferenceService>())).IsTrue();
        await Assert.That(provider.GetRequiredService<ISingleInstanceCoordinator>()).IsNotNull();
        var updates = provider.GetRequiredService<IApplicationUpdateService>();
        await Assert.That(ReferenceEquals(updates, provider.GetRequiredService<ApplicationUpdateService>())).IsTrue();
        var activity = provider.GetRequiredService<IAgentActivityService>();
        await Assert.That(ReferenceEquals(activity, provider.GetRequiredService<Application.Activity.AgentActivityService>())).IsTrue();
    }
}