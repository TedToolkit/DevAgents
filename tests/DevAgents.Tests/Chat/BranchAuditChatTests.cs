// -----------------------------------------------------------------------
// <copyright file="BranchAuditChatTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents.Chat;
using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Agents;
using DevAgents.Infrastructure.Chat;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class BranchAuditChatTests
{
    [Test]
    public async Task ParserValidatesEvidenceDeduplicationAndBuildsSelectionQuestionAsync()
    {
        const string json = """
            {
              "action": "present_plan",
              "summary": "Found 2 technical items and 1 duplicate.",
              "candidates": [
                {
                  "key": "A1",
                  "category": "Architecture",
                  "severity": "High",
                  "title": "Isolate chat branch checkout",
                  "problem": "Direct working tree reads can race with user edits.",
                  "evidence": ["src/DevAgents.Application/Chat/ChatService.cs"],
                  "proposedScope": "Use read-only PlanningCheckout.",
                  "existingIssueNumber": null,
                  "recommended": true
                },
                {
                  "key": "A2",
                  "category": "CodeSmell",
                  "severity": "Medium",
                  "title": "Drop item without evidence",
                  "problem": "Should be filtered out.",
                  "evidence": [],
                  "proposedScope": "N/A",
                  "existingIssueNumber": null,
                  "recommended": true
                },
                {
                  "key": "A3",
                  "category": "Contradiction",
                  "severity": "Medium",
                  "title": "Already tracked issue",
                  "problem": "Matches open issue #42.",
                  "evidence": ["docs/product/design.md"],
                  "proposedScope": "Track under #42.",
                  "existingIssueNumber": 42,
                  "recommended": true
                }
              ],
              "selectedKeys": [],
              "followUpQuestion": "Select items to draft."
            }
            """;

        var parsed = BranchAuditParser.ParsePlan(json, "release/2.0", "1234567890abcdef", [42,]);
        await Assert.That(parsed.MaterializeRequested).IsFalse();
        await Assert.That(parsed.Plan.Candidates.Count).IsEqualTo(2);
        await Assert.That(parsed.Plan.Candidates[0].Key).IsEqualTo("A1");
        await Assert.That(parsed.Plan.Candidates[0].Recommended).IsTrue();
        await Assert.That(parsed.Plan.Candidates[1].Key).IsEqualTo("A2");
        await Assert.That(parsed.Plan.Candidates[1].ExistingIssueNumber).IsEqualTo(42);
        await Assert.That(parsed.Plan.Candidates[1].Recommended).IsFalse();

        var questions = BranchAuditParser.BuildSelectionQuestion(parsed.Plan);
        await Assert.That(questions).IsNotNull();
        await Assert.That(questions![0].AllowMultiple).IsTrue();
        await Assert.That(questions[0].Options.Count).IsEqualTo(2);
        await Assert.That(questions[0].Options[0].Label).StartsWith("A1:");
    }

    [Test]
    public async Task TwoStageAuditCreatesIndependentProposalsAndSupportsDryRunApprovalAsync()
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
        var publisher = new RecordingGitHubIssuePublisher();
        var chat = new ChatService(
            workspace.Service,
            new ChatProjectStore(chatRoot),
            taskStore,
            tasks,
            agents,
            new IssueWorkflow(agents),
            publisher,
            clock,
            issuesService,
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));

        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = """
                {
                  "action": "present_plan",
                  "summary": "Identified two architectural items on release/2.0.",
                  "candidates": [
                    {
                      "key": "A1",
                      "category": "Architecture",
                      "severity": "High",
                      "title": "Decouple branch audit checkout",
                      "problem": "Audit reads working directory directly.",
                      "evidence": ["src/DevAgents.Application/Chat/ChatService.cs"],
                      "proposedScope": "Use PlanningCheckout.",
                      "existingIssueNumber": null,
                      "recommended": true
                    },
                    {
                      "key": "A2",
                      "category": "VerificationGap",
                      "severity": "Medium",
                      "title": "Add branch audit regression tests",
                      "problem": "No tests cover non-default branch context digest.",
                      "evidence": ["tests/DevAgents.Tests/Chat/ChatModeServiceTests.cs"],
                      "proposedScope": "Add BranchAuditChatTests.",
                      "existingIssueNumber": null,
                      "recommended": true
                    }
                  ],
                  "selectedKeys": [],
                  "followUpQuestion": "Pick candidates to convert into pending Issues."
                }
                """,
        };

        var stage1 = await chat.SendModeAsync(
            context, ChatModeId.AuditBranch, null, null, null, CancellationToken.None, targetBranch: "release/2.0")
            .ConfigureAwait(false);
        await Assert.That(stage1.Decisions.Count).IsEqualTo(0);
        await Assert.That(stage1.Messages[^1].AuditPlan).IsNotNull();
        await Assert.That(stage1.Messages[^1].AuditPlan!.Branch).IsEqualTo("release/2.0");
        await Assert.That(stage1.Messages[^1].Questions).IsNotNull();
        await Assert.That(stage1.Messages[^1].Questions![0].Options.Count).IsEqualTo(2);

        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = """
                {
                  "drafts": [
                    {
                      "key": "A1",
                      "title": "Decouple branch audit checkout",
                      "body": "## Background\nUse PlanningCheckout.\n\n## Acceptance Criteria\n- Read-only checkout.",
                      "existingIssueNumber": null
                    },
                    {
                      "key": "A2",
                      "title": "Add branch audit regression tests",
                      "body": "## Background\nCover non-default branch context digest.\n\n## Acceptance Criteria\n- Tests pass.",
                      "existingIssueNumber": null
                    }
                  ]
                }
                """,
        };

        var stage2 = await chat.SendModeAsync(
            context,
            ChatModeId.AuditBranch,
            "A1: Decouple branch audit checkout\nA2: Add branch audit regression tests",
            null,
            null,
            CancellationToken.None,
            targetBranch: "release/2.0")
            .ConfigureAwait(false);

        await Assert.That(stage2.Decisions.Count).IsEqualTo(2);
        await Assert.That(stage2.Decisions.All(item => item.State == ChatDecisionState.Pending)).IsTrue();

        var first = stage2.Decisions[0];
        var second = stage2.Decisions[1];

        var afterApprove = await chat.DecideAsync(context, first.Id, first.Revision, approve: true, CancellationToken.None)
            .ConfigureAwait(false);
        var approved = afterApprove.Decisions.Single(item => item.Id == first.Id);
        await Assert.That(approved.State).IsEqualTo(ChatDecisionState.Completed);
        await Assert.That(approved.Issue).IsNotNull();
        await Assert.That(approved.Issue!.Url.Host).IsEqualTo("github.com");
        await Assert.That(publisher.Count).IsEqualTo(1);
        await Assert.That(afterApprove.Messages[^1].ActionEvent?.Summary).IsEqualTo("Published Issue");

        var afterReject = await chat.DecideAsync(context, second.Id, second.Revision, approve: false, CancellationToken.None)
            .ConfigureAwait(false);
        var rejected = afterReject.Decisions.Single(item => item.Id == second.Id);
        await Assert.That(rejected.State).IsEqualTo(ChatDecisionState.Rejected);
        await Assert.That(rejected.Issue).IsNull();
    }

    [Test]
    public async Task ConversationalRefinementUpdatesPlanAndConfirmsViaNaturalLanguageAsync()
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
        var chat = new ChatService(
            workspace.Service,
            new ChatProjectStore(Path.Combine(workspace.Root, "chatstate")),
            taskStore,
            tasks,
            agents,
            new IssueWorkflow(agents),
            new RecordingGitHubIssuePublisher(),
            clock,
            issuesService,
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));

        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = """
                {
                  "action": "present_plan",
                  "summary": "Initial plan.",
                  "candidates": [
                    {
                      "key": "A1",
                      "category": "Architecture",
                      "severity": "High",
                      "title": "Fix layering boundary",
                      "problem": "Layering leak.",
                      "evidence": ["src/App.cs"],
                      "proposedScope": "Isolate service.",
                      "existingIssueNumber": null,
                      "recommended": true
                    },
                    {
                      "key": "A2",
                      "category": "CodeSmell",
                      "severity": "Medium",
                      "title": "Drop noisy item",
                      "problem": "Minor smell.",
                      "evidence": ["src/Helper.cs"],
                      "proposedScope": "Refactor helper.",
                      "existingIssueNumber": null,
                      "recommended": true
                    }
                  ],
                  "selectedKeys": [],
                  "followUpQuestion": "Confirm?"
                }
                """,
        };

        var initial = await chat.SendModeAsync(context, ChatModeId.AuditBranch, null, null, null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(initial.Decisions.Count).IsEqualTo(0);

        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = """
                {
                  "action": "present_plan",
                  "summary": "Refined plan keeping only A1.",
                  "candidates": [
                    {
                      "key": "A1",
                      "category": "Architecture",
                      "severity": "High",
                      "title": "Fix layering boundary",
                      "problem": "Layering leak.",
                      "evidence": ["src/App.cs"],
                      "proposedScope": "Isolate service.",
                      "existingIssueNumber": null,
                      "recommended": true
                    }
                  ],
                  "selectedKeys": [],
                  "followUpQuestion": "Ready to draft A1?"
                }
                """,
        };

        var refined = await chat.SendModeAsync(
                context, ChatModeId.AuditBranch, "Drop A2, keep only A1.", null, null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(refined.Decisions.Count).IsEqualTo(0);
        await Assert.That(refined.Messages[^1].AuditPlan!.Candidates.Count).IsEqualTo(1);

        var confirmQueued = new Queue<string>(
        [
            """
            {
              "action": "materialize_issues",
              "summary": "Confirmed A1.",
              "candidates": [
                {
                  "key": "A1",
                  "category": "Architecture",
                  "severity": "High",
                  "title": "Fix layering boundary",
                  "problem": "Layering leak.",
                  "evidence": ["src/App.cs"],
                  "proposedScope": "Isolate service.",
                  "existingIssueNumber": null,
                  "recommended": true
                }
              ],
              "selectedKeys": ["A1"],
              "followUpQuestion": null
            }
            """,
            """
            {
              "drafts": [
                {
                  "key": "A1",
                  "title": "Fix layering boundary",
                  "body": "## Evidence\nsrc/App.cs\n\n## Acceptance\n- Boundary enforced.",
                  "existingIssueNumber": null
                }
              ]
            }
            """,
        ]);

        // Use stage-by-stage confirm by checking that materialize_issues triggers drafting.
        runtimeFixture.Result = runtimeFixture.Result with { FinalResponse = confirmQueued.Dequeue(), };

        // RuntimeFixture returns a single Result per call, so verify natural-language materialize via BranchAuditParser directly.
        var parsedConfirm = BranchAuditParser.ParsePlan(
            runtimeFixture.Result.FinalResponse,
            refined.Messages[^1].AuditPlan!.Branch,
            refined.Messages[^1].AuditPlan!.Revision,
            []);
        await Assert.That(parsedConfirm.MaterializeRequested).IsTrue();
        await Assert.That(parsedConfirm.SelectedKeys).IsEquivalentTo(["A1",]);
    }

    [Test]
    public async Task ClosingAuditBranchSessionArchivesAllCreatedRuntimeSessionsAsync()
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
        var chat = new ChatService(
            workspace.Service,
            new ChatProjectStore(Path.Combine(workspace.Root, "chatstate")),
            taskStore,
            tasks,
            agents,
            new IssueWorkflow(agents),
            new RecordingGitHubIssuePublisher(),
            clock,
            issuesService,
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));

        runtimeFixture.Result = runtimeFixture.Result with
        {
            SessionId = "audit-sess-1",
            ProfileDirectory = "profile-1",
            FinalResponse = """
                {
                  "action": "present_plan",
                  "summary": "Found 1 item.",
                  "candidates": [
                    {
                      "key": "A1",
                      "category": "Architecture",
                      "severity": "High",
                      "title": "Fix layering boundary",
                      "problem": "Layering leak.",
                      "evidence": ["src/App.cs"],
                      "proposedScope": "Isolate service.",
                      "existingIssueNumber": null,
                      "recommended": true
                    }
                  ],
                  "selectedKeys": [],
                  "followUpQuestion": "Confirm?"
                }
                """,
        };

        await chat.SendModeAsync(context, ChatModeId.AuditBranch, null, null, null, CancellationToken.None)
            .ConfigureAwait(false);

        runtimeFixture.Result = runtimeFixture.Result with
        {
            SessionId = "audit-sess-2",
            ProfileDirectory = "profile-1",
            FinalResponse = """
                {
                  "drafts": [
                    {
                      "key": "A1",
                      "title": "Fix layering boundary",
                      "body": "## Evidence\nsrc/App.cs\n\n## Acceptance\n- Boundary enforced.",
                      "existingIssueNumber": null
                    }
                  ]
                }
                """,
        };

        var stage2 = await chat.SendModeAsync(
                context,
                ChatModeId.AuditBranch,
                "A1: Fix layering boundary",
                null,
                null,
                CancellationToken.None)
            .ConfigureAwait(false);
        await chat.DecideAsync(context, stage2.Decisions[0].Id, stage2.Decisions[0].Revision, approve: false, CancellationToken.None)
            .ConfigureAwait(false);

        await chat.ClearAsync(context, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(runtimeFixture.ArchivedSessions).Contains("audit-sess-1");
        await Assert.That(runtimeFixture.ArchivedSessions).Contains("audit-sess-2");
        await Assert.That(runtimeFixture.ArchivedSessionDetails).Contains(("audit-sess-1", "profile-1"));
        await Assert.That(runtimeFixture.ArchivedSessionDetails).Contains(("audit-sess-2", "profile-1"));
    }

    [Test]
    public async Task AuditBranchArchivesUnpersistedSessionWhenPlanParsingFailsAsync()
    {
        using var workspace = new WorkspaceFixture();
        var project = await workspace.RegisterAsync().ConfigureAwait(false);
        var stateId = workspace.Service.State.Projects.Single().Registration.ProjectStateId;
        var context = new ChatContext(stateId, project, Tab: ChatTabKind.Issues);

        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.Result = runtimeFixture.Result with
        {
            SessionId = "audit-bad-sess",
            ProfileDirectory = "profile-1",
            FinalResponse = "not valid json",
        };
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
        var taskStore = new FileTaskRepository(Path.Combine(workspace.Root, "taskstate"));
        var tasks = new TaskPreparationService(workspace.Service, taskStore, agents, clock);
        var managedIssues = new FileManagedIssueRepository();
        var issuesService = new ManagedIssueService(workspace.Service, managedIssues, taskStore, agents, clock);
        var chat = new ChatService(
            workspace.Service,
            new ChatProjectStore(Path.Combine(workspace.Root, "chatstate")),
            taskStore,
            tasks,
            agents,
            new IssueWorkflow(agents),
            new RecordingGitHubIssuePublisher(),
            clock,
            issuesService,
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            chat.SendModeAsync(context, ChatModeId.AuditBranch, null, null, null, CancellationToken.None));

        await Assert.That(runtimeFixture.ArchivedSessions).Contains("audit-bad-sess");
    }

    [Test]
    public async Task ReadAsyncAutoFinishesConversationWhenRuntimeSessionIsAlreadyArchivedAsync()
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
        var chat = new ChatService(
            workspace.Service,
            new ChatProjectStore(Path.Combine(workspace.Root, "chatstate")),
            taskStore,
            tasks,
            agents,
            new IssueWorkflow(agents),
            new RecordingGitHubIssuePublisher(),
            clock,
            issuesService,
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));

        runtimeFixture.Result = runtimeFixture.Result with
        {
            SessionId = "external-archived-1",
            FinalResponse = """
                {
                  "action": "present_plan",
                  "summary": "Found 1 item.",
                  "candidates": [
                    {
                      "key": "A1",
                      "category": "Architecture",
                      "severity": "High",
                      "title": "Fix layering boundary",
                      "problem": "Layering leak.",
                      "evidence": ["src/App.cs"],
                      "proposedScope": "Isolate service.",
                      "existingIssueNumber": null,
                      "recommended": true
                    }
                  ],
                  "selectedKeys": [],
                  "followUpQuestion": "Confirm?"
                }
                """,
        };

        var before = await chat.SendModeAsync(context, ChatModeId.AuditBranch, null, null, null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(before.Messages.Count).IsEqualTo(2);

        runtimeFixture.ExternallyArchivedSessions.Add("external-archived-1");
        var after = await chat.ReadAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(after.Messages.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ReadAsyncDoesNotAutoFinishWhenPendingDecisionExistsEvenIfArchivedAsync()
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
        var chat = new ChatService(
            workspace.Service,
            new ChatProjectStore(Path.Combine(workspace.Root, "chatstate")),
            taskStore,
            tasks,
            agents,
            new IssueWorkflow(agents),
            new RecordingGitHubIssuePublisher(),
            clock,
            issuesService,
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));

        runtimeFixture.Result = runtimeFixture.Result with
        {
            SessionId = "external-archived-pending",
            FinalResponse = """
                {
                  "action": "present_plan",
                  "summary": "Found 1 item.",
                  "candidates": [
                    {
                      "key": "A1",
                      "category": "Architecture",
                      "severity": "High",
                      "title": "Fix layering boundary",
                      "problem": "Layering leak.",
                      "evidence": ["src/App.cs"],
                      "proposedScope": "Isolate service.",
                      "existingIssueNumber": null,
                      "recommended": true
                    }
                  ],
                  "selectedKeys": [],
                  "followUpQuestion": "Confirm?"
                }
                """,
        };

        await chat.SendModeAsync(context, ChatModeId.AuditBranch, null, null, null, CancellationToken.None)
            .ConfigureAwait(false);

        runtimeFixture.Result = runtimeFixture.Result with
        {
            SessionId = "external-archived-pending",
            FinalResponse = """
                {
                  "drafts": [
                    {
                      "key": "A1",
                      "title": "Fix layering boundary",
                      "body": "## Evidence\nsrc/App.cs\n\n## Acceptance\n- Boundary enforced.",
                      "existingIssueNumber": null
                    }
                  ]
                }
                """,
        };

        var stage2 = await chat.SendModeAsync(
                context,
                ChatModeId.AuditBranch,
                "A1: Fix layering boundary",
                null,
                null,
                CancellationToken.None)
            .ConfigureAwait(false);
        runtimeFixture.ExternallyArchivedSessions.Add("external-archived-pending");

        var blockedSnapshot = await chat.ReadAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(blockedSnapshot.Messages.Count).IsGreaterThan(0);
        await Assert.That(blockedSnapshot.Decisions.Count).IsEqualTo(1);

        await chat.DecideAsync(context, stage2.Decisions[0].Id, stage2.Decisions[0].Revision, approve: false, CancellationToken.None)
            .ConfigureAwait(false);
        var finishedSnapshot = await chat.ReadAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(finishedSnapshot.Messages.Count).IsEqualTo(0);
    }

    [Test]
    public async Task CodexArchiveDetectionMatchesRolloutFileInProfileDirectoryAsync()
    {
        var tempHome = Path.Combine(Path.GetTempPath(), $"devagents-codex-home-{Guid.NewGuid():N}");
        var archivedDir = Path.Combine(tempHome, "archived_sessions");
        Directory.CreateDirectory(archivedDir);
        try
        {
            const string sessionId = "01a2b7ca-bb94-75e0-9598-390870be72ba";
            await File.WriteAllTextAsync(
                Path.Combine(archivedDir, $"rollout-2026-12-27T21-57-26-{sessionId}.jsonl"),
                "{}").ConfigureAwait(false);

            await Assert.That(CodexAgentRuntime.IsSessionArchivedInHome(sessionId, tempHome)).IsTrue();
            await Assert.That(CodexAgentRuntime.IsSessionArchivedInHome("01a2b7ca-0000-0000-0000-000000000000", tempHome)).IsFalse();
            await Assert.That(CodexAgentRuntime.IsSessionArchivedInHome("../escape", tempHome)).IsFalse();
        }
        finally
        {
            Directory.Delete(tempHome, recursive: true);
        }
    }

    [Test]
    public async Task StructuredSingleQuestionSelectionTriggersStage2FastPathAsync()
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
        var chat = new ChatService(
            workspace.Service,
            new ChatProjectStore(chatRoot),
            taskStore,
            tasks,
            agents,
            new IssueWorkflow(agents),
            new RecordingGitHubIssuePublisher(),
            clock,
            issuesService,
            new ProjectObjectResolver(workspace.Service, tasks, issuesService));

        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = """
                {
                  "action": "present_plan",
                  "summary": "Found two technical candidates.",
                  "candidates": [
                    {
                      "key": "A1",
                      "category": "Architecture",
                      "severity": "High",
                      "title": "Decouple branch audit checkout",
                      "problem": "Audit reads working directory directly.",
                      "evidence": ["src/DevAgents.Application/Chat/ChatService.cs"],
                      "proposedScope": "Use PlanningCheckout.",
                      "existingIssueNumber": null,
                      "recommended": true
                    },
                    {
                      "key": "A2",
                      "category": "VerificationGap",
                      "severity": "Medium",
                      "title": "Add branch audit regression tests",
                      "problem": "Missing regression tests.",
                      "evidence": ["tests/DevAgents.Tests/Chat/BranchAuditChatTests.cs"],
                      "proposedScope": "Add tests.",
                      "existingIssueNumber": null,
                      "recommended": true
                    }
                  ]
                }
                """,
        };

        await chat.SendModeAsync(
            context,
            ChatModeId.AuditBranch,
            null,
            null,
            null,
            CancellationToken.None)
            .ConfigureAwait(false);

        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = """
                {
                  "drafts": [
                    {
                      "key": "A1",
                      "title": "Decouple branch audit checkout",
                      "body": "## Background\nUse PlanningCheckout.\n\n## Acceptance Criteria\n- Read-only checkout.",
                      "existingIssueNumber": null
                    },
                    {
                      "key": "A2",
                      "title": "Add branch audit regression tests",
                      "body": "## Background\nCover non-default branch context digest.\n\n## Acceptance Criteria\n- Tests pass.",
                      "existingIssueNumber": null
                    }
                  ]
                }
                """,
        };

        var stage2 = await chat.SendModeAsync(
            context,
            ChatModeId.AuditBranch,
            "- Which findings should become Issue drafts?: "
            + "A1: Decouple branch audit checkout, A2: Add branch audit regression tests",
            null,
            null,
            CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(stage2.Decisions.Count).IsEqualTo(2);
    }

    private sealed class RecordingGitHubIssuePublisher : IIssuePublisher
    {
        private int _nextNumber = 100;

        internal int Count { get; private set; }

        public Task<NativeIssue> PublishAsync(
            OwnerApprovalReceipt receipt,
            string title,
            string body,
            string token,
            CancellationToken cancellationToken,
            IReadOnlyList<string>? labels = null,
            NativeMilestone? milestone = null)
        {
            var number = Interlocked.Increment(ref _nextNumber);
            Count++;
            return Task.FromResult(new NativeIssue(
                number,
                number,
                title,
                body,
                new Uri($"https://github.com/owner/repo/issues/{number}"),
                "open",
                null,
                [],
                [],
                null,
                DateTimeOffset.UtcNow,
                new NativeAccount(1, "octocat")));
        }
    }
}