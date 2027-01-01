// -----------------------------------------------------------------------
// <copyright file="ScopeAgentSettingsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Agents.Evaluators;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Desktop.Services;

namespace DevAgents.Tests;

internal sealed class ScopeAgentSettingsTests
{
    [Test]
    public async Task ScopeSettingsInheritOutputLanguageAndMergeAgentAssignmentsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var root = Path.Combine(Path.GetTempPath(), $"devagents-scope-agent-{Guid.NewGuid():N}");
        var workspaceScope = new WorkspaceSettingsScope(root);

        await fixture.Service.UpdateScopeSettingsAsync(workspaceScope,
            new WorkspaceScopeOverrides(
                OutputLanguage: AppearanceLanguage.SimplifiedChinese,
                AgentAssignments:
                [
                    new(AgentRole.Default, Runtime: RuntimeKind.Codex, ModelId: "gpt-5.4", ReasoningEffort: "high"),
                    new(AgentRole.Prepare, Runtime: RuntimeKind.Gemini, ModelId: "gemini-2.5-pro"),
                ]),
            CancellationToken.None).ConfigureAwait(false);

        var groupScope = new WorkspaceSettingsScope(root, RepositoryPlatform.GitHub, "github.com", "TedToolkit");
        await fixture.Service.UpdateScopeSettingsAsync(groupScope,
            new WorkspaceScopeOverrides(
                AgentAssignments:
                [
                    new(AgentRole.Prepare, Runtime: RuntimeKind.Codex, ModelId: "gpt-5.4-mini", ReasoningEffort: "medium"),
                ]),
            CancellationToken.None).ConfigureAwait(false);

        var resolved = await fixture.Service.ReadScopeSettingsAsync(groupScope, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(resolved.Effective.OutputLanguage).IsEqualTo(AppearanceLanguage.SimplifiedChinese);
        var assignments = resolved.Effective.AgentAssignments!;
        await Assert.That(assignments.Single(item => item.Role == AgentRole.Default).Runtime).IsEqualTo(RuntimeKind.Codex);
        var prepare = assignments.Single(item => item.Role == AgentRole.Prepare);
        await Assert.That(prepare.Runtime).IsEqualTo(RuntimeKind.Codex);
        await Assert.That(prepare.ModelId).IsEqualTo("gpt-5.4-mini");
        await Assert.That(prepare.ReasoningEffort).IsEqualTo("medium");
        await Assert.That(prepare.Fallbacks).IsNull();

        var projectScope = new WorkspaceSettingsScope(root, RepositoryPlatform.GitHub, "github.com", "TedToolkit", Guid.NewGuid());
        await fixture.Service.UpdateScopeSettingsAsync(projectScope,
            new WorkspaceScopeOverrides(
                AgentAssignments:
                [
                    new(
                        AgentRole.Developer,
                        Runtime: RuntimeKind.Codex,
                        ModelId: "gpt-5.4",
                        ReasoningEffort: "high",
                        Fallbacks:
                        [
                            new(Runtime: RuntimeKind.Gemini, ModelId: "gemini-2.5-pro", ReasoningEffort: "high"),
                        ]),
                ]),
            CancellationToken.None).ConfigureAwait(false);

        var projectResolved = await fixture.Service.ReadScopeSettingsAsync(projectScope, CancellationToken.None).ConfigureAwait(false);
        var developer = projectResolved.Effective.AgentAssignments!.Single(item => item.Role == AgentRole.Developer);
        await Assert.That(developer.ResolveCandidates().Count).IsEqualTo(2);
        await Assert.That(developer.Fallbacks![0].Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(developer.Fallbacks[0].ModelId).IsEqualTo("gemini-2.5-pro");

        var resolvedLang = OutputLanguageResolver.Resolve(resolved.Effective.OutputLanguage, "en-US");
        await Assert.That(resolvedLang.CultureTag).IsEqualTo("zh-CN");
    }

    [Test]
    public async Task TaskAdmissionPreservesConfirmationItemsAndSkipsAutoQueueingAsync()
    {
        var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new("https://api.github.com/"), 10);
        var nativeIssue = new NativeIssue(
            101,
            1,
            "Add cleanup policy",
            "Need cleanup policy",
            new("https://github.com/o/r/issues/1"),
            "open",
            null,
            [],
            [],
            null,
            DateTimeOffset.UtcNow);
        var source = new ObservedIssue(nativeIssue, "rev-1", true);
        var data = new TaskProjectData(2, Guid.NewGuid(), project, 0, [], [], [], [source,]);
        var preparation = new TaskPreparation(
            Guid.NewGuid(),
            [source.Reference,],
            "development",
            Queue: true,
            PreparationStatus.Preparing,
            [],
            [],
            [],
            null,
            null);
        var proposal = new PlannerProposal(
            [
                new(101, "rev-1", [new("R1", "Support retention days", "development", TaskCriterionKind.Outcome),]),
            ],
            [
                new(
                    "T1",
                    "Feature",
                    "配置清理策略",
                    "实现项目级清理策略",
                    "未明确默认保留天数",
                    ["新增保留天数配置",],
                    ["不得删除未合并分支",],
                    [new("AC-1", "可配置保留天数", "单元测试通过"),],
                    "development",
                    [new(101, "rev-1", "R1", ["AC-1",]),],
                    [],
                    "配置与调度实现",
                    ConfirmationItems:
                    [
                        new("默认保留多少天？", "7 天", "Scope", 101),
                    ]),
            ],
            [],
            [],
            "Emitted imperfect Task with confirmation item.");

        var targets = new Dictionary<string, string>(StringComparer.Ordinal) { ["development"] = new('a', 40), };
        var updated = TaskAdmission.Apply(data, preparation, proposal, targets);

        var admitted = updated.Tasks.Single();
        await Assert.That(admitted.QueueOrder).IsNull();
        await Assert.That(admitted.Current.ConfirmationItems).IsNotNull();
        await Assert.That(admitted.Current.ConfirmationItems!.Count).IsEqualTo(1);

        var legacy = admitted with { QueueOrder = 1, Revisions = [admitted.Current with { ConfirmationItems = null, },], };
        var preview = TaskPreviewPresentation.Create(legacy, [legacy,], Guid.NewGuid(), null);
        await Assert.That(preview.Status).IsEqualTo(PreparedTaskStatus.Backlog);
        await Assert.That(preview.CanQueue).IsTrue();

        var layer1 = TaskCompletenessEvaluator.EvaluateDeterministic(admitted.Current);
        await Assert.That(layer1.IsComplete).IsFalse();

        var definition = admitted.Current;
        var answers = new TaskDefinitionEdit(definition.Title, definition.Objective, definition.Context,
            definition.Scope, definition.Constraints, definition.AcceptanceCriteria, definition.Deliverable,
            ConfirmationItems: definition.ConfirmationItems, ConfirmationAnswers: ["Use the Issue wording.",]);
        var answered = TaskDefinitionEditing.Apply(admitted, definition.Revision, answers);
        await Assert.That(answered.Context).Contains("Owner answer: Use the Issue wording.");
        await Assert.That(answered.ConfirmationItems).IsNotNull();
        await Assert.That(() => TaskDefinitionEditing.Apply(admitted, definition.Revision, answers with { ConfirmationAnswers = [], }))
            .Throws<InvalidOperationException>();
        await Assert.That(() => TaskDefinitionEditing.Apply(admitted, definition.Revision + 1, answers))
            .Throws<InvalidOperationException>();

        var edited = TaskDefinitionEditing.Apply(
            admitted,
            admitted.Current.Revision,
            new TaskDefinitionEdit(
                admitted.Current.Title,
                admitted.Current.Objective,
                admitted.Current.Context,
                admitted.Current.Scope,
                admitted.Current.Constraints,
                admitted.Current.AcceptanceCriteria,
                admitted.Current.Deliverable,
                ClearConfirmationItems: true));
        await Assert.That(edited.ConfirmationItems).IsNull();
        await Assert.That(TaskCompletenessEvaluator.EvaluateDeterministic(edited).IsComplete).IsTrue();
    }

    [Test]
    public async Task ApplicationScopeAgentAssignmentsInheritAcrossAllFiveRolesAsync()
    {
        using var fixture = new WorkspaceFixture();
        var root = Path.Combine(Path.GetTempPath(), $"devagents-app-agent-{Guid.NewGuid():N}");
        AgentRole[] roles =
        [
            AgentRole.Chat,
            AgentRole.Prepare,
            AgentRole.Validation,
            AgentRole.Developer,
            AgentRole.Reviewer,
        ];
        var appAssignments = roles
            .Select(role => new AgentRoleAssignment(role, null, RuntimeKind.Gemini, $"model-{role}"))
            .ToArray();

        await fixture.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(null),
            new WorkspaceScopeOverrides(AgentAssignments: appAssignments),
            CancellationToken.None).ConfigureAwait(false);

        var workspaceResolved = await fixture.Service.ReadScopeSettingsAsync(
            new WorkspaceSettingsScope(root), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(workspaceResolved.Overrides.AgentAssignments).IsNull();
        await Assert.That(workspaceResolved.Parent.AgentAssignments?.Count).IsEqualTo(5);
        await Assert.That(workspaceResolved.Effective.AgentAssignments?.Count).IsEqualTo(5);
        foreach (var role in roles)
        {
            var effective = workspaceResolved.Effective.AgentAssignments!.Single(item => item.Role == role);
            await Assert.That(effective.Runtime).IsEqualTo(RuntimeKind.Gemini);
            await Assert.That(effective.ModelId).IsEqualTo($"model-{role}");
        }
    }

    [Test]
    public async Task DeleteRemoteBranchAfterMergeInheritsAndOverridesAcrossScopesAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);

        var rootScope = new WorkspaceSettingsScope(fixture.Root);
        var defaultResolved = await fixture.Service.ReadScopeSettingsAsync(rootScope, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(defaultResolved.Effective.DeleteRemoteBranchAfterMerge).IsTrue();

        await fixture.Service.UpdateScopeSettingsAsync(
            rootScope,
            new WorkspaceScopeOverrides(DeleteRemoteBranchAfterMerge: false),
            CancellationToken.None).ConfigureAwait(false);

        var project = fixture.Service.State.Projects.Single().Registration;
        var projectScope = new WorkspaceSettingsScope(
            fixture.Root, project.Identity.Provider, "github.com", "o", project.ProjectStateId, project.Identity);
        var inherited = await fixture.Service.ReadScopeSettingsAsync(projectScope, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(inherited.Overrides.DeleteRemoteBranchAfterMerge).IsNull();
        await Assert.That(inherited.Effective.DeleteRemoteBranchAfterMerge).IsFalse();

        await fixture.Service.UpdateScopeSettingsAsync(
            projectScope,
            new WorkspaceScopeOverrides(DeleteRemoteBranchAfterMerge: true),
            CancellationToken.None).ConfigureAwait(false);

        var overridden = await fixture.Service.ReadScopeSettingsAsync(projectScope, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(overridden.Overrides.DeleteRemoteBranchAfterMerge).IsTrue();
        await Assert.That(overridden.Effective.DeleteRemoteBranchAfterMerge).IsTrue();
    }
}