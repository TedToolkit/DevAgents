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
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Chat;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class ChatModeServiceTests
{
    [Test]
    public async Task InteractiveSchemasKeepTheirQuestionLimitsAndOptionContractAsync()
    {
        var chat = ChatReplySchema.CreateSchema().GetProperty("properties").GetProperty("questions");
        var project = ChatReplySchema.CreateProjectSchema().GetProperty("properties").GetProperty("questions");
        var issue = IssueAuthoringSchemas.CreateInteractiveSchema().GetProperty("properties").GetProperty("questions");
        var audit = BranchAuditSchemas.CreatePlanSchema().GetProperty("properties").GetProperty("clarifyingQuestions");
        await Assert.That(JsonElement.DeepEquals(chat, project)).IsTrue();
        await Assert.That(JsonElement.DeepEquals(chat, issue)).IsTrue();
        await Assert.That(chat.GetProperty("maxItems").GetInt32()).IsEqualTo(4);
        await Assert.That(audit.GetProperty("maxItems").GetInt32()).IsEqualTo(3);

        var question = chat.GetProperty("items");
        await Assert.That(JsonElement.DeepEquals(question, audit.GetProperty("items"))).IsTrue();
        var options = question.GetProperty("properties").GetProperty("options");
        await Assert.That(options.GetProperty("minItems").GetInt32()).IsEqualTo(2);
        await Assert.That(options.GetProperty("maxItems").GetInt32()).IsEqualTo(6);
        await Assert.That(options.GetProperty("items").GetProperty("required").EnumerateArray().Select(field => field.GetString()!))
            .IsEquivalentTo(["label", "description", "isRecommended",]);
    }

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

        var image = new ChatImage("image/png", new byte[] { 1, 2, 3, });
        var snapshot = await chat.SendModeAsync(context, ChatModeId.Ask, "How does inheritance work?", null, null,
                CancellationToken.None, images: [image, image,])
            .ConfigureAwait(false);
        await Assert.That(runtimeFixture.LastRequest?.Images?.Count).IsEqualTo(2);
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
            TokenUsage: new(120, 45, TotalTokens: 165),
            SessionId: "sess-42");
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
        await Assert.That(roundTrip[0].SessionId).IsEqualTo("sess-42");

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
        await Assert.That(legacy[0].SessionId).IsNull();
    }

    [Test]
    public async Task ClosingProjectChatArchivesPersistedSessionsWithoutCrossScopeLeakAsync()
    {
        using var workspace = new WorkspaceFixture();
        var project = await workspace.RegisterAsync().ConfigureAwait(false);
        var stateId = workspace.Service.State.Projects.Single().Registration.ProjectStateId;
        var scopeA = new ChatContext(stateId, project, Tab: ChatTabKind.Issues);
        var scopeB = new ChatContext(stateId, project, Tab: ChatTabKind.Tasks);

        var sessionIds = new Queue<string>(["chat-sess-1", "chat-sess-2", "chat-sess-1", "chat-sess-other",]);
        var runtimeFixture = new RuntimeFixture()
        {
            RunHook = (_, _) =>
            {
                var nextSessionId = sessionIds.Dequeue();
                const string payload = """{"reply":"Checked.","questions":[],"suggestedModeSwitch":null}""";
                return Task.FromResult(new AgentRunResult(
                    RuntimeKind.Codex, "model-a", "high", nextSessionId, $"run-{nextSessionId}",
                    AgentRunStatus.Completed, false, payload, [], null));
            },
        };
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
        var taskStore = new FileTaskRepository(Path.Combine(workspace.Root, "taskstate"));
        var tasks = new TaskPreparationService(workspace.Service, taskStore, agents, clock);
        var managedIssues = new FileManagedIssueRepository();
        var issuesService = new ManagedIssueService(workspace.Service, managedIssues, taskStore, agents, clock);
        var chatRoot = Path.Combine(workspace.Root, "chatstate");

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
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));

        await chat.SendModeAsync(scopeA, ChatModeId.Ask, "First turn", null, null, CancellationToken.None).ConfigureAwait(false);
        await chat.SendModeAsync(scopeA, ChatModeId.Ask, "Second turn", null, null, CancellationToken.None).ConfigureAwait(false);
        var snapA = await chat.SendModeAsync(scopeA, ChatModeId.Ask, "Third turn", null, null, CancellationToken.None)
            .ConfigureAwait(false);
        var snapB = await chat.SendModeAsync(scopeB, ChatModeId.Ask, "Other tab turn", null, null, CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(runtimeFixture.LastRequest!.ArchiveSessionAfterCompletion).IsFalse();
        await Assert.That(runtimeFixture.LastRequest.SessionTitle).StartsWith("[DevAgents] Chat");
        await Assert.That(snapA.Messages.Count(m => m.SessionId is not null)).IsEqualTo(3);
        await Assert.That(snapB.Messages[^1].SessionId).IsEqualTo("chat-sess-other");

        await chat.ClearAsync(scopeA, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(runtimeFixture.ArchivedSessions).IsEquivalentTo(["chat-sess-1", "chat-sess-2",]);

        await chat.ClearAsync(scopeA, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(runtimeFixture.ArchivedSessions.Count).IsEqualTo(2);

        var restartedChat = new ChatService(
            workspace.Service,
            new ChatProjectStore(chatRoot),
            taskStore,
            tasks,
            agents,
            new IssueWorkflow(agents),
            new FailingPublisher(),
            clock,
            issuesService,
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));
        await restartedChat.ClearAsync(scopeB, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(runtimeFixture.ArchivedSessions).IsEquivalentTo(["chat-sess-1", "chat-sess-2", "chat-sess-other",]);
    }

    [Test]
    public async Task ClosingAggregateChatArchivesTrackedSessionsAsync()
    {
        using var workspace = new WorkspaceFixture();
        await workspace.RegisterAsync().ConfigureAwait(false);
        var aggregateScope = new AggregateChatScope(workspace.Root);

        var runtimeFixture = new RuntimeFixture()
        {
            Result = new(
                RuntimeKind.Codex, "model-a", "high", "agg-sess-1", "agg-run-1",
                AgentRunStatus.Completed, false, """{"reply":"Aggregate answer.","questions":[],"suggestedModeSwitch":null}""",
                [], null),
        };
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
        var taskStore = new FileTaskRepository(Path.Combine(workspace.Root, "taskstate"));
        var tasks = new TaskPreparationService(workspace.Service, taskStore, agents, clock);
        var managedIssues = new FileManagedIssueRepository();
        var issuesService = new ManagedIssueService(workspace.Service, managedIssues, taskStore, agents, clock);
        var chatRoot = Path.Combine(workspace.Root, "chatstate");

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
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));

        var image = new ChatImage("image/png", new byte[] { 3, 2, 1, });
        await Assert.That(() => chat.SendAggregateModeAsync(aggregateScope, ChatModeId.PlanProject, "Plan",
                CancellationToken.None, [image,]))
            .Throws<InvalidOperationException>().WithMessageContaining("Switch to Ask", StringComparison.Ordinal);
        var snapshot = await chat.SendAggregateModeAsync(aggregateScope, ChatModeId.Ask, "Check aggregate",
                CancellationToken.None, [image, image,])
            .ConfigureAwait(false);
        await Assert.That(runtimeFixture.LastRequest?.Images?.Count).IsEqualTo(2);
        await Assert.That(snapshot.Messages[^1].SessionId).IsEqualTo("agg-sess-1");

        await chat.ClearAggregateAsync(aggregateScope, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(runtimeFixture.ArchivedSessions).IsEquivalentTo(["agg-sess-1",]);

        await chat.ClearAggregateAsync(aggregateScope, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(runtimeFixture.ArchivedSessions.Count).IsEqualTo(1);
    }

    [Test]
    public async Task AgentSessionArchiveScopeDeduplicatesAndResistsSingleFailureAsync()
    {
        var gateway = new ResilientArchiveGateway();
        var scope = new AgentSessionArchiveScope(gateway);
        await using (scope.ConfigureAwait(false))
        {
            scope.Track(RuntimeKind.Codex, "ok-sess-1", "C:/repo");
            scope.Track(RuntimeKind.Codex, " ok-sess-1 ", "C:/repo");
            scope.Track(RuntimeKind.Codex, "fail-sess", "C:/repo");
            scope.Track(RuntimeKind.Codex, "   ", "C:/repo");
            scope.Track(RuntimeKind.ClaudeCode, "ok-sess-2", "C:/repo");
            scope.Track(new AgentRunResult(RuntimeKind.Gemini, null, null, null, null,
                AgentRunStatus.Completed, false, "ok", [], null), "C:/repo");
        }

        await Assert.That(gateway.Archived).IsEquivalentTo(
        [
            (RuntimeKind.Codex, "ok-sess-1"),
            (RuntimeKind.ClaudeCode, "ok-sess-2"),
        ]);
    }

    private sealed class ResilientArchiveGateway : IAgentExecutionGateway
    {
        public List<(RuntimeKind Runtime, string SessionId)> Archived { get; } = [];

        public bool InteractiveBusy
        {
            get
            {
                return false;
            }
        }

        public Task<AgentRunResult> ExecuteAsync(AgentExecutionRequest request, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task ArchiveSessionAsync(
            RuntimeKind runtime, string sessionId, string workingDirectory, string? profileDirectory,
            CancellationToken cancellationToken)
        {
            if (sessionId == "fail-sess")
            {
                throw new IOException("Simulated archive failure.");
            }

            Archived.Add((runtime, sessionId));
            return Task.CompletedTask;
        }
    }

    [Test]
    public async Task MultiTurnChatResumesSessionIdAndResetsAfterCloseAsync()
    {
        using var workspace = new WorkspaceFixture();
        var project = await workspace.RegisterAsync().ConfigureAwait(false);
        var stateId = workspace.Service.State.Projects.Single().Registration.ProjectStateId;
        var context = new ChatContext(stateId, project, Tab: ChatTabKind.Issues);

        var observedResumes = new List<string?>();
        var runtimeFixture = new RuntimeFixture()
        {
            RunHook = (request, _) =>
            {
                observedResumes.Add(request.ResumeSessionId);
                if (observedResumes.Count == 2)
                {
                    return Task.FromResult(new AgentRunResult(
                        RuntimeKind.Codex, "model-a", "high", "chat-sess-1", "run-failed",
                        AgentRunStatus.Failed, true, null, [], "Interrupted"));
                }

                const string payload = """{"reply":"Ok.","questions":[],"suggestedModeSwitch":null}""";
                return Task.FromResult(new AgentRunResult(
                    RuntimeKind.Codex, "model-a", "high", "chat-sess-1", "run-1",
                    AgentRunStatus.Completed, false, payload, [], null));
            },
        };
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
        var taskStore = new FileTaskRepository(Path.Combine(workspace.Root, "taskstate"));
        var tasks = new TaskPreparationService(workspace.Service, taskStore, agents, clock);
        var managedIssues = new FileManagedIssueRepository();
        var issuesService = new ManagedIssueService(workspace.Service, managedIssues, taskStore, agents, clock);
        var chatRoot = Path.Combine(workspace.Root, "chatstate");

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
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));

        await chat.SendModeAsync(context, ChatModeId.Ask, "Turn 1", null, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => chat.SendModeAsync(context, ChatModeId.Ask, "Interrupted", null, null, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(runtimeFixture.ArchivedSessions).IsEmpty();
        await chat.SendModeAsync(context, ChatModeId.Ask, "Turn 2", null, null, CancellationToken.None).ConfigureAwait(false);
        await chat.ClearAsync(context, CancellationToken.None).ConfigureAwait(false);
        await chat.SendModeAsync(context, ChatModeId.Ask, "New session turn 1", null, null, CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(observedResumes).IsEquivalentTo([null, "chat-sess-1", "chat-sess-1", null,]);
    }

    [Test]
    public async Task AgentWorkflowSkipsResumeSessionIdWhenRuntimeOrProfileDiffersAsync()
    {
        using var workspace = new WorkspaceFixture();
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);

        _ = await agents.AnalyzeAsync(
            workspace.Checkout,
            "Check cross-runtime guard",
            null,
            null,
            null,
            CancellationToken.None,
            resumeSessionId: "gemini-sess-1",
            resumeSessionRuntime: RuntimeKind.Gemini).ConfigureAwait(false);

        await Assert.That(runtimeFixture.LastRequest).IsNotNull();
        await Assert.That(runtimeFixture.LastRequest!.ResumeSessionId).IsNull();
    }

    [Test]
    public async Task ProfileDirectoryPersistsAndPropagatesToArchiveAsync()
    {
        using var workspace = new WorkspaceFixture();
        var project = await workspace.RegisterAsync().ConfigureAwait(false);
        var stateId = workspace.Service.State.Projects.Single().Registration.ProjectStateId;
        var context = new ChatContext(stateId, project, Tab: ChatTabKind.Issues);

        var profileDir = Path.Combine(workspace.Root, "profiles", "work-a");
        var runtimeFixture = new RuntimeFixture()
        {
            KnownProfiles =
            [
                new(Guid.NewGuid(), RuntimeKind.Codex, profileDir, false, "Work"),
            ],
            Preference = new(Runtime: RuntimeKind.Codex, SelectedProfileId: null),
            RunHook = (_, _) =>
            {
                const string payload = """{"reply":"Done.","questions":[],"suggestedModeSwitch":null}""";
                return Task.FromResult(new AgentRunResult(
                    RuntimeKind.Codex, "model-a", "high", "prof-sess-1", "run-prof",
                    AgentRunStatus.Completed, false, payload, [], null, ProfileDirectory: profileDir));
            },
        };
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
        var taskStore = new FileTaskRepository(Path.Combine(workspace.Root, "taskstate"));
        var tasks = new TaskPreparationService(workspace.Service, taskStore, agents, clock);
        var managedIssues = new FileManagedIssueRepository();
        var issuesService = new ManagedIssueService(workspace.Service, managedIssues, taskStore, agents, clock);
        var chatRoot = Path.Combine(workspace.Root, "chatstate");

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
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));

        var snapshot = await chat.SendModeAsync(context, ChatModeId.Ask, "Check profile", null, null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(snapshot.Messages[^1].ProfileDirectory).IsEqualTo(profileDir);

        await chat.ClearAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(runtimeFixture.ArchivedSessionDetails.Count).IsEqualTo(1);
        await Assert.That(runtimeFixture.ArchivedSessionDetails[0].SessionId).IsEqualTo("prof-sess-1");
        await Assert.That(runtimeFixture.ArchivedSessionDetails[0].ProfileDirectory).IsEqualTo(profileDir);
    }

    [Test]
    public async Task DeterministicDigestsLocalizeToChineseAndDoneTaskSuppressesReviseSuggestionAsync()
    {
        using var workspace = new WorkspaceFixture();
        var project = await workspace.RegisterAsync().ConfigureAwait(false);
        var stateId = workspace.Service.State.Projects.Single().Registration.ProjectStateId;
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
        var taskStore = new FileTaskRepository(Path.Combine(workspace.Root, "taskstate"));
        var tasks = new TaskPreparationService(workspace.Service, taskStore, agents, clock);
        var managedIssues = new FileManagedIssueRepository();
        var issuesService = new ManagedIssueService(workspace.Service, managedIssues, taskStore, agents, clock);
        var chatRoot = Path.Combine(workspace.Root, "chatstate");
        var appearanceFixture = new AppearanceFixture("zh-CN");
        using var appearance = appearanceFixture.CreateService();

        var createdTask = await tasks.CreateManualTaskAsync(
            workspace.Root,
            stateId,
            project,
            new TaskCreateRequest(
                "Development",
                "Completed task",
                "Verify blocker check",
                "Context",
                ["src/App.cs",],
                ["Keep clean",],
                [new("c1", "Done", "Verify"),],
                "main",
                "Done"),
            CancellationToken.None).ConfigureAwait(false);
        await tasks.ControlAsync(project, createdTask.Id, TaskControlAction.Cancel, CancellationToken.None)
            .ConfigureAwait(false);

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
            appearance: appearance);

        var digestSnapshot = await chat.SendModeAsync(
            new(stateId, project, Tab: ChatTabKind.Issues),
            ChatModeId.RecentDigest,
            null,
            null,
            null,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(digestSnapshot.Messages[^1].Text).Contains("近期动态摘要");
        await Assert.That(digestSnapshot.Messages[^1].Text).Contains("共 1 个任务、0 个准备项");
        await Assert.That(digestSnapshot.Messages[^1].Text).DoesNotContain("Total:");

        var registration = workspace.Service.State.Projects.Single().Registration;
        var projectSettingsScope = WorkspaceScopeSettingsCoordinator.ProjectScope(workspace.Root, registration);
        await workspace.Service.UpdateScopeSettingsAsync(
            projectSettingsScope,
            new WorkspaceScopeOverrides(IssueSyncIntervalSeconds: 120),
            CancellationToken.None).ConfigureAwait(false);
        var settingsSnapshot = await chat.SendModeAsync(
            new(stateId, project, Tab: ChatTabKind.Settings),
            ChatModeId.AuditSettings,
            null,
            null,
            null,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(settingsSnapshot.Messages[^1].Text).Contains("120s");
        await Assert.That(settingsSnapshot.Messages[^1].Text).Contains("已覆盖");

        var blockerSnapshot = await chat.SendModeAsync(
            new(stateId, project, TaskId: createdTask.Id),
            ChatModeId.ExplainBlockers,
            null,
            null,
            null,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(blockerSnapshot.Messages[^1].Text).Contains("阻塞诊断");
        await Assert.That(blockerSnapshot.Messages[^1].SuggestedModeSwitch).IsNull();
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

    private sealed class FailingPublisher : IIssuePublisher
    {
        public Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
            CancellationToken cancellationToken, IReadOnlyList<string>? labels = null, NativeMilestone? milestone = null)
        {
            throw new InvalidOperationException("Unexpected remote publish.");
        }
    }
}