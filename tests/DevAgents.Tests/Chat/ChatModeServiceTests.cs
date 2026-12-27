// -----------------------------------------------------------------------
// <copyright file="ChatModeServiceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Agents.Chat;
using DevAgents.Application.Activity;
using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Chat;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class ChatModeServiceTests
{
    [Test]
    public async Task DeterministicPresetsRunWithoutAiOrRemoteCallsAsync()
    {
        using var workspace = new WorkspaceFixture();
        var project = await workspace.RegisterAsync().ConfigureAwait(false);
        var stateId = workspace.Service.State.Projects.Single().Registration.ProjectStateId;
        var context = new ChatContext(stateId, project, Tab: ChatTabKind.Issues);

        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
        var taskStore = new FileTaskRepository(Path.Combine(workspace.Root, "taskstate"));
        var tasks = new TaskPreparationService(workspace.Service, taskStore, agents, clock);
        var managedIssues = new FileManagedIssueRepository();
        var issuesService = new ManagedIssueService(workspace.Service, managedIssues, taskStore, agents, clock);
        var chatRoot = Path.Combine(workspace.Root, "chatstate");
        using var activity = new AgentActivityService(new InMemoryActivityStore());

        var createdTask = await tasks.CreateManualTaskAsync(
            workspace.Root,
            stateId,
            project,
            new TaskCreateRequest(
                "Development",
                "Investigate mode digest",
                "Summarize local task state",
                "Local context",
                ["src/App.cs",],
                ["Keep read-only",],
                [new("c1", "Digest works", "Verify"),],
                "main",
                "Done"),
            CancellationToken.None).ConfigureAwait(false);

        await activity.PublishAsync(new AgentActivityMessage(
            Guid.NewGuid(),
            clock.GetUtcNow(),
            AgentActivityRole.Planner,
            AgentActivityEventKind.TaskValidationPassed,
            AgentActivityAttention.Informational,
            new AgentActivityTarget(workspace.Root, stateId, project, "owner/repo", ProjectObjectKind.Task, createdTask.Id),
            SubjectTitle: createdTask.Current.Title), CancellationToken.None).ConfigureAwait(false);

        var chat = new ChatService(
            workspace.Service,
            new ChatProjectStore(chatRoot),
            taskStore,
            tasks,
            agents,
            new IssueWorkflow(agents),
            new FailingPublisher(),
            clock,
            issuesService,
            new ProjectObjectResolver(workspace.Service, tasks, issuesService),
            activity: activity);

        var readsBefore = workspace.Reads;
        workspace.Failure = new("Offline", false, true);
        workspace.RepositoryReadFailure = new("Offline", false, true);
        workspace.RepositoryLookupFailure = new("Offline", false, true);

        var digestSnapshot = await chat.SendModeAsync(context, ChatModeId.RecentDigest, null, null, null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(0);
        await Assert.That(workspace.Reads).IsEqualTo(readsBefore);
        await Assert.That(digestSnapshot.Messages.Count).IsEqualTo(2);
        await Assert.That(digestSnapshot.Messages[0].ModeId).IsEqualTo(ChatModeId.RecentDigest);
        await Assert.That(digestSnapshot.Messages[0].IsPresetTrigger).IsTrue();
        await Assert.That(digestSnapshot.Messages[1].Author).IsEqualTo("Harness");
        await Assert.That(digestSnapshot.Messages[1].Text).Contains("Recent Activity Digest");
        await Assert.That(digestSnapshot.Messages[1].Text).Contains(createdTask.Current.Title);
        await Assert.That(digestSnapshot.Messages[1].SuggestedModeSwitch).IsNull();

        var blockerSnapshot = await chat.SendModeAsync(
            context with { Tab = null, TaskId = createdTask.Id, },
            ChatModeId.ExplainBlockers,
            null,
            null,
            null,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(0);
        await Assert.That(blockerSnapshot.Messages[^1].Text).Contains($"Task &{createdTask.Id} Blocker Check");

        var setupSnapshot = await chat.SendModeAsync(
            context with { Tab = ChatTabKind.Setup, },
            ChatModeId.AuditSetup,
            null,
            null,
            null,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(0);
        await Assert.That(setupSnapshot.Messages[^1].Text).Contains("Setup Audit");

        var settingsSnapshot = await chat.SendModeAsync(
            context with { Tab = ChatTabKind.Settings, },
            ChatModeId.AuditSettings,
            null,
            null,
            null,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(0);
        await Assert.That(settingsSnapshot.Messages[^1].Text).Contains("Settings Audit");
        await Assert.That(settingsSnapshot.Messages[^1].SuggestedModeSwitch).IsNull();

        var aggregateSnapshot = await chat.SendAggregateModeAsync(new(), ChatModeId.RecentDigest, null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(0);
        await Assert.That(aggregateSnapshot.Messages[^1].Text).Contains("Recent Activity Digest");
        await Assert.That(aggregateSnapshot.Messages[^1].SuggestedModeSwitch).IsNull();
    }

    [Test]
    public async Task RejectsDisallowedModesAndFiltersSuggestedModeSwitchAsync()
    {
        using var workspace = new WorkspaceFixture();
        var project = await workspace.RegisterAsync().ConfigureAwait(false);
        var stateId = workspace.Service.State.Projects.Single().Registration.ProjectStateId;
        var context = new ChatContext(stateId, project, Tab: ChatTabKind.Settings);

        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = """
                {
                  "reply": "You can ask about settings overrides here.",
                  "questions": [],
                  "suggestedModeSwitch": {
                    "targetMode": "ReviseTask",
                    "reason": "Disallowed in settings tab",
                    "suggestedPrompt": "Revise it"
                  }
                }
                """,
        };
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
        var taskStore = new FileTaskRepository(Path.Combine(workspace.Root, "taskstate"));
        var tasks = new TaskPreparationService(workspace.Service, taskStore, agents, clock);
        var managedIssues = new ManagedIssueService(workspace.Service, new FileManagedIssueRepository(), taskStore, agents, clock);
        var chat = new ChatService(
            workspace.Service,
            new ChatProjectStore(Path.Combine(workspace.Root, "chatstate")),
            taskStore,
            tasks,
            agents,
            new IssueWorkflow(agents),
            new FailingPublisher(),
            clock,
            managedIssues,
            new ProjectObjectResolver(workspace.Service, tasks, managedIssues));

        await Assert.That(() =>
                chat.SendModeAsync(context, ChatModeId.ReviseTask, "Try anyway", null, null, CancellationToken.None))
            .Throws<InvalidOperationException>();

        var snapshot = await chat.SendModeAsync(context, ChatModeId.Ask, "How does inheritance work?", null, null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(snapshot.Messages[^1].SuggestedModeSwitch).IsNull();

        var parsed = ChatReplyParser.ParseDetailed("""
            {
              "reply": "Consider splitting this into a separate Issue.",
              "questions": [],
              "suggestedModeSwitch": {
                "targetMode": "FollowUpIssue",
                "reason": "Keep the current Task focused",
                "suggestedPrompt": "Draft a follow-up Issue for cleanup"
              }
            }
            """);
        await Assert.That(parsed.SuggestedModeSwitch?.TargetMode).IsEqualTo(ChatModeId.FollowUpIssue);
        await Assert.That(parsed.SuggestedModeSwitch?.SuggestedPrompt).IsEqualTo("Draft a follow-up Issue for cleanup");
    }

    [Test]
    public async Task ChatMessageSerializationPreservesModeAndRemainsBackwardCompatibleAsync()
    {
        var modern = new ChatMessage(
            Guid.NewGuid(),
            RuntimeFixture.ObservedAt,
            "Agent",
            "Suggested switch",
            ModeId: ChatModeId.Ask,
            SuggestedModeSwitch: new(ChatModeId.FollowUpIssue, "Separate scope", "Create follow-up"),
            IsPresetTrigger: true,
            Runtime: RuntimeKind.Gemini,
            ModelId: "gemini-2.5-pro",
            ReasoningEffort: "high",
            TokenUsage: new(120, 45, TotalTokens: 165));
        var json = JsonSerializer.Serialize([modern,], ChatJsonContext.Default.ChatMessageArray);
        var roundTrip = JsonSerializer.Deserialize(json, ChatJsonContext.Default.ChatMessageArray);
        await Assert.That(roundTrip).IsNotNull();
        await Assert.That(roundTrip![0].ModeId).IsEqualTo(ChatModeId.Ask);
        await Assert.That(roundTrip[0].SuggestedModeSwitch?.TargetMode).IsEqualTo(ChatModeId.FollowUpIssue);
        await Assert.That(roundTrip[0].IsPresetTrigger).IsTrue();
        await Assert.That(roundTrip[0].Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(roundTrip[0].ModelId).IsEqualTo("gemini-2.5-pro");
        await Assert.That(roundTrip[0].ReasoningEffort).IsEqualTo("high");
        await Assert.That(roundTrip[0].TokenUsage?.EffectiveTotal).IsEqualTo(165);

        const string legacyJson = """
            [
              {
                "id": "11111111-1111-1111-1111-111111111111",
                "at": "2026-12-20T00:00:00Z",
                "author": "Owner",
                "text": "Legacy prompt"
              }
            ]
            """;
        var legacy = JsonSerializer.Deserialize(legacyJson, ChatJsonContext.Default.ChatMessageArray);
        await Assert.That(legacy).IsNotNull();
        await Assert.That(legacy![0].ModeId).IsNull();
        await Assert.That(legacy[0].SuggestedModeSwitch).IsNull();
    }

    private sealed class InMemoryActivityStore : IAgentActivityStore
    {
        private IReadOnlyList<AgentActivityMessage> _messages = [];

        public IReadOnlyList<AgentActivityMessage> Read()
        {
            return _messages;
        }

        public void Write(IReadOnlyList<AgentActivityMessage> messages)
        {
            _messages = messages;
        }
    }

    private sealed class FailingPublisher : IGitHubIssuePublisher
    {
        public Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
            CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Unexpected remote publish.");
        }
    }
}