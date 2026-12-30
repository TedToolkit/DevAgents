// -----------------------------------------------------------------------
// <copyright file="ConfigurationOptionsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Infrastructure.Agents;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DevAgents.Tests;

internal sealed class ConfigurationOptionsTests
{
    [Test]
    public async Task CompositionBindsAllConfiguredSectionsFromConfigurationAsync()
    {
        var values = new Dictionary<string, string?>()
        {
            ["Updates:MaxRedirects"] = "9",
            ["Workspace:MaxRefreshConcurrency"] = "6",
            ["Providers:GitLabIssueBatchSize"] = "42",
            ["Runtimes:UsageStaleMultiplier"] = "3",
            ["Storage:LockTimeout"] = "00:00:12",
        };
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var path = Path.Combine(Path.GetTempPath(), $"devagents-cfg-{Guid.NewGuid():N}", "runtime.json");
        var provider = DevAgentsComposition.Create(
            new CodexRuntimeOptions("codex"),
            new RuntimePreferenceStoreOptions(path),
            configuration: configuration);
        await using var lifetime = provider.ConfigureAwait(false);

        await Assert.That(provider.GetRequiredService<IOptions<UpdateServiceOptions>>().Value.MaxRedirects).IsEqualTo(9);
        await Assert.That(provider.GetRequiredService<IOptions<WorkspaceServiceOptions>>().Value.MaxRefreshConcurrency).IsEqualTo(6);
        await Assert.That(provider.GetRequiredService<IOptions<ProviderClientOptions>>().Value.GitLabIssueBatchSize).IsEqualTo(42);
        await Assert.That(provider.GetRequiredService<IOptions<AgentRuntimeOptions>>().Value.UsageStaleMultiplier).IsEqualTo(3);
        await Assert.That(provider.GetRequiredService<IOptions<FileLockOptions>>().Value.LockTimeout)
            .IsEqualTo(TimeSpan.FromSeconds(12));
    }

    [Test]
    public async Task AppSettingsJsonFileExistsAndBindsAllSectionsAsync()
    {
        var appSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        await Assert.That(File.Exists(appSettingsPath)).IsTrue();
        var config = new ConfigurationBuilder()
            .AddJsonFile(appSettingsPath, optional: false, reloadOnChange: false)
            .Build();

        var updates = config.GetSection(UpdateServiceOptions.SECTION_NAME).Get<UpdateServiceOptions>();
        var workspace = config.GetSection(WorkspaceServiceOptions.SECTION_NAME).Get<WorkspaceServiceOptions>();
        var providers = config.GetSection(ProviderClientOptions.SECTION_NAME).Get<ProviderClientOptions>();
        var runtimes = config.GetSection(AgentRuntimeOptions.SECTION_NAME).Get<AgentRuntimeOptions>();
        var storage = config.GetSection(FileLockOptions.SECTION_NAME).Get<FileLockOptions>();

        await Assert.That(updates).IsNotNull();
        await Assert.That(workspace).IsNotNull();
        await Assert.That(providers).IsNotNull();
        await Assert.That(runtimes).IsNotNull();
        await Assert.That(storage).IsNotNull();
        await Assert.That(updates!.CheckInterval).IsEqualTo(TimeSpan.FromDays(1));
        await Assert.That(workspace!.SchedulerTickInterval).IsEqualTo(TimeSpan.FromSeconds(1));
        await Assert.That(providers!.GitLabIssueBatchSize).IsEqualTo(20);
        await Assert.That(runtimes!.ExecutionTimeout).IsEqualTo(TimeSpan.FromMinutes(10));
        await Assert.That(storage!.LockRetryDelay).IsEqualTo(TimeSpan.FromMilliseconds(50));
    }

    [Test]
    public async Task RuntimePreferenceValidatesAndRoundTripsMaxConcurrentTasksAsync()
    {
        var fixture = new RuntimeFixture();
        using var service = fixture.CreateService();

        var invalid = await service.SetPreferenceAsync(
            new RuntimePreference(RuntimeKind.Codex, MaxConcurrentTasks: 0),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(invalid.PreferenceError).Contains("at least 1");

        var updated = await service.SetPreferenceAsync(
            new RuntimePreference(RuntimeKind.Codex, MaxConcurrentTasks: 4, MaxConcurrentReviews: 3, MaxConcurrentAgents: 2),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(updated.PreferenceError).IsNull();
        await Assert.That(updated.Preference.EffectiveMaxConcurrentTasks).IsEqualTo(4);
        await Assert.That(updated.Preference.EffectiveMaxConcurrentReviews).IsEqualTo(3);
        await Assert.That(fixture.Read().EffectiveMaxConcurrentTasks).IsEqualTo(4);
        await Assert.That(fixture.Read().EffectiveMaxConcurrentReviews).IsEqualTo(3);

        await Assert.That(fixture.Read().EffectiveMaxConcurrentAgents).IsEqualTo(2);
        var invalidAgents = await service.SetPreferenceAsync(
            updated.Preference with { MaxConcurrentAgents = 0, }, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(invalidAgents.PreferenceError).Contains("at least 1");
        await Assert.That(fixture.Read().EffectiveMaxConcurrentAgents).IsEqualTo(2);

        var invalidReviews = await service.SetPreferenceAsync(
            new RuntimePreference(RuntimeKind.Codex, MaxConcurrentReviews: 0),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(invalidReviews.PreferenceError).Contains("at least 1");
    }

    [Test]
    public async Task WorkspaceScopeOverridesInheritDefaultIssueQueryAcrossScopesAsync()
    {
        using var fixture = new WorkspaceFixture();
        var root = Path.Combine(Path.GetTempPath(), $"devagents-scope-query-{Guid.NewGuid():N}");
        var workspaceScope = new WorkspaceSettingsScope(root);
        var groupScope = new WorkspaceSettingsScope(root, RepositoryPlatform.GitHub, "github.com", "tedtoolkit");

        await fixture.Service.UpdateScopeSettingsAsync(
            workspaceScope,
            new WorkspaceScopeOverrides(DefaultIssueQuery: "label:bug "),
            CancellationToken.None).ConfigureAwait(false);

        var inherited = await fixture.Service.ReadScopeSettingsAsync(groupScope, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(inherited.Effective.DefaultIssueQuery).IsEqualTo("label:bug ");
        await Assert.That(inherited.Parent.DefaultIssueQuery).IsEqualTo("label:bug ");
        await Assert.That(inherited.Overrides.DefaultIssueQuery).IsNull();
    }
}