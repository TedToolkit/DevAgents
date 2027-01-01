// -----------------------------------------------------------------------
// <copyright file="IssueAuthoringTests.cs" company="TedToolkit">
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
using DevAgents.Infrastructure.Chat;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class IssueAuthoringTests
{
    [Test]
    public async Task ParserHandlesClarifyDraftLegacyFallbackAndRejectsMarkersAsync()
    {
        const string clarifyJson = """
            {
              "action": "clarify",
              "reply": "Before I draft this Issue, please clarify two details:",
              "questions": [
                {
                  "id": "scope",
                  "prompt": "Which platforms should be included?",
                  "allowMultiple": true,
                  "options": [
                    { "label": "GitHub", "description": "GitHub REST API", "isRecommended": true },
                    { "label": "GitLab", "description": "GitLab REST API", "isRecommended": true }
                  ]
                }
              ],
              "draft": null
            }
            """;
        var clarify = IssueAuthoringParser.ParseInteractiveTurn(clarifyJson);
        await Assert.That(clarify.ShouldClarify).IsTrue();
        await Assert.That(clarify.Questions).IsNotNull();
        await Assert.That(clarify.Questions!.Count).IsEqualTo(1);
        await Assert.That(clarify.Draft).IsNull();

        const string legacyJson = """
            {
              "Title": "Legacy Issue Title",
              "Body": "Legacy Issue Body",
              "ExistingIssueNumber": null
            }
            """;
        var legacy = IssueAuthoringParser.ParseInteractiveTurn(legacyJson);
        await Assert.That(legacy.ShouldClarify).IsFalse();
        await Assert.That(legacy.Draft).IsNotNull();
        await Assert.That(legacy.Draft!.Title).IsEqualTo("Legacy Issue Title");

        const string markerJson = """
            {
              "action": "draft_issue",
              "reply": "Draft ready.",
              "questions": [],
              "draft": {
                "title": "Bad Issue",
                "body": "Contains devagents:goal:abc",
                "existingIssueNumber": null
              }
            }
            """;
        await Assert.That(() => IssueAuthoringParser.ParseInteractiveTurn(markerJson))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task NativeIssuePublisherRouterDispatchesByPlatformAndRejectsUnsupportedAsync()
    {
        var githubStub = new StubPlatformPublisher(RepositoryPlatform.GitHub);
        var gitlabStub = new StubPlatformPublisher(RepositoryPlatform.GitLab);
        var router = new NativeIssuePublisherRouter([githubStub, gitlabStub,]);

        var githubScope = new ChatContext(Guid.NewGuid(), new(RepositoryPlatform.GitHub, new Uri("https://api.github.com"), 1));
        var gitlabScope = new ChatContext(Guid.NewGuid(), new(RepositoryPlatform.GitLab, new Uri("https://gitlab.com/api/v4"), 2));

        var ghReceipt = new OwnerApprovalReceipt(githubScope, Guid.NewGuid(), 1, AgentEffect.WriteRemoteIssueOrComment,
            IssuePublication.PayloadDigest("GH Title", "GH Body"), "ctx", DateTimeOffset.UtcNow);
        var glReceipt = new OwnerApprovalReceipt(gitlabScope, Guid.NewGuid(), 1, AgentEffect.WriteRemoteIssueOrComment,
            IssuePublication.PayloadDigest("GL Title", "GL Body"), "ctx", DateTimeOffset.UtcNow);

        var ghResult = await router.PublishAsync(ghReceipt, "GH Title", "GH Body", "token", CancellationToken.None)
            .ConfigureAwait(false);
        var glResult = await router.PublishAsync(glReceipt, "GL Title", "GL Body", "token", CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(ghResult.Title).IsEqualTo("GH Title");
        await Assert.That(glResult.Title).IsEqualTo("GL Title");
        await Assert.That(githubStub.Count).IsEqualTo(1);
        await Assert.That(gitlabStub.Count).IsEqualTo(1);

        var emptyRouter = new NativeIssuePublisherRouter([githubStub,]);
        await Assert.That(() => emptyRouter.PublishAsync(glReceipt, "GL Title", "GL Body", "token", CancellationToken.None))
            .Throws<IssuePublicationRejectedException>();
    }

    [Test]
    public async Task GitLabProviderRejectsInvalidPublicationReceiptsAsync()
    {
        var provider = new GitLabProjectProvider();
        var gitlabScope = new ChatContext(Guid.NewGuid(), new(RepositoryPlatform.GitLab, new Uri("https://gitlab.com/api/v4"), 42));
        var githubScope = new ChatContext(Guid.NewGuid(), new(RepositoryPlatform.GitHub, new Uri("https://api.github.com"), 42));

        var wrongProvider = new OwnerApprovalReceipt(githubScope, Guid.NewGuid(), 1, AgentEffect.WriteRemoteIssueOrComment,
            IssuePublication.PayloadDigest("Title", "Body"), "ctx", DateTimeOffset.UtcNow);
        await Assert.That(() => provider.PublishAsync(wrongProvider, "Title", "Body", "token", CancellationToken.None))
            .Throws<IssuePublicationRejectedException>();

        var wrongEffect = new OwnerApprovalReceipt(gitlabScope, Guid.NewGuid(), 1, AgentEffect.ReviseTaskDefinition,
            IssuePublication.PayloadDigest("Title", "Body"), "ctx", DateTimeOffset.UtcNow);
        await Assert.That(() => provider.PublishAsync(wrongEffect, "Title", "Body", "token", CancellationToken.None))
            .Throws<IssuePublicationRejectedException>();

        var tamperedDigest = new OwnerApprovalReceipt(gitlabScope, Guid.NewGuid(), 1, AgentEffect.WriteRemoteIssueOrComment,
            IssuePublication.PayloadDigest("Other", "Body"), "ctx", DateTimeOffset.UtcNow);
        await Assert.That(() => provider.PublishAsync(tamperedDigest, "Title", "Body", "token", CancellationToken.None))
            .Throws<IssuePublicationRejectedException>();
    }

    [Test]
    public async Task DraftIssueClarifiesThenAuthorsUsingIssueAuthorRoleAndSetupIssuesContextAsync()
    {
        using var workspace = new WorkspaceFixture();
        workspace.SetupTreePaths =
        [
            "/README.md",
            ".github/ISSUE_TEMPLATE/bug_report.yml",
            "docs/issues/authoring.md",
        ];
        workspace.SetupFileContents = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [".github/ISSUE_TEMPLATE/bug_report.yml"] = """
                name: Bug Report
                description: Report a reproducible bug
                body:
                  - type: textarea
                    id: repro
                    attributes:
                      label: Reproduction Steps
                """,
        };

        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        var project = await workspace.RegisterAsync().ConfigureAwait(false);
        await workspace.Service.SaveProjectSetupAsync(
            project,
            new ProjectSetupConfiguration(
                null,
                [],
                [],
                [],
                [],
                [],
                [],
                Issues: [".github/ISSUE_TEMPLATE/**",],
                IssuesPrompt: "Always include Non-Goals and Reproduction Steps."),
            CancellationToken.None).ConfigureAwait(false);
        await workspace.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(workspace.Root, ProjectIdentity: project),
            new WorkspaceScopeOverrides(AgentAssignments:
            [
                new(AgentRole.IssueAuthor, Runtime: RuntimeKind.Codex, ModelId: "model-a", ReasoningEffort: "high"),
            ]),
            CancellationToken.None).ConfigureAwait(false);

        var runtimeFixture = new RuntimeFixture()
        {
            Result = new(
                RuntimeKind.Codex,
                "gpt-5.4-issue-author",
                "high",
                "sess-issue-1",
                "run-clarify",
                AgentRunStatus.Completed,
                false,
                """
                {
                  "action": "clarify",
                  "reply": "Could you clarify the target scope before I draft the Issue?",
                  "questions": [
                    {
                      "id": "scope",
                      "prompt": "Which component needs fixing?",
                      "allowMultiple": false,
                      "options": [
                        { "label": "ChatService", "description": "Application layer", "isRecommended": true },
                        { "label": "Desktop UI", "description": "Presentation layer", "isRecommended": false }
                      ]
                    }
                  ],
                  "draft": null
                }
                """,
                [],
                null),
        };

        var publisher = new StubPlatformPublisher(RepositoryPlatform.GitHub);
        using var runtime = runtimeFixture.CreateService();
        var chat = CreateChat(workspace, runtimeFixture, runtime, publisher);
        var context = new ChatContext(workspace.Service.State.Projects.Single().Registration.ProjectStateId, project);

        var turn1 = await chat.SendModeAsync(
            context,
            ChatModeId.DraftIssue,
            "Fix the template bug",
            null,
            null,
            CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(turn1.Decisions).IsEmpty();
        await Assert.That(turn1.Messages[^1].Author).IsEqualTo("Issue Author");
        await Assert.That(turn1.Messages[^1].Questions).IsNotNull();
        await Assert.That(turn1.Messages[^1].Questions!.Count).IsEqualTo(1);
        await Assert.That(runtimeFixture.LastRequest?.Preference.ModelId).IsEqualTo("model-a");
        await Assert.That(runtimeFixture.LastRequest?.Prompt).Contains("bug_report.yml");
        await Assert.That(runtimeFixture.LastRequest?.Prompt).Contains("Reproduction Steps");
        await Assert.That(runtimeFixture.LastRequest?.Prompt).Contains("Always include Non-Goals and Reproduction Steps.");
        await Assert.That(runtimeFixture.LastRequest?.Prompt).Contains("Non-Goals / Out of Scope");
        await Assert.That(runtimeFixture.LastRequest?.Prompt).Contains("Prioritize `Issues`");
        await Assert.That(workspace.PlanningRevisions.Count).IsGreaterThan(0);

        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = """
                {
                  "action": "draft_issue",
                  "reply": "Drafted the Issue based on your clarification.",
                  "questions": [],
                  "draft": {
                    "title": "Fix template handling in ChatService",
                    "body": "## Summary\nFix template loading in ChatService.",
                    "existingIssueNumber": null,
                    "labels": ["BUG", "unknown-label"]
                  }
                }
                """,
            RunId = "run-draft",
        };

        var turn2 = await chat.SendModeAsync(
            context,
            ChatModeId.DraftIssue,
            "- Which component needs fixing?: ChatService",
            null,
            null,
            CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(turn2.Decisions.Count).IsEqualTo(1);
        var decision = turn2.Decisions[0];
        await Assert.That(decision.State).IsEqualTo(ChatDecisionState.Pending);
        await Assert.That(decision.Title).IsEqualTo("Fix template handling in ChatService");
        await Assert.That(decision.Markdown).Contains(IssuePublication.GoalMarker("Fix the template bug"));
        await Assert.That(runtimeFixture.LastRequest?.ResumeSessionId).IsEqualTo("sess-issue-1");

        var approved = await chat.DecideAsync(context, decision.Id, decision.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(approved.Decisions[0].State).IsEqualTo(ChatDecisionState.Completed);
        await Assert.That(publisher.Count).IsEqualTo(1);
    }

    [Test]
    public async Task IncompleteIssueReplyExplainsFailureWithoutRecordingRawOutputAsync()
    {
        using var workspace = new WorkspaceFixture();
        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        var project = await workspace.RegisterAsync().ConfigureAwait(false);
        var fixture = new RuntimeFixture();
        fixture.Result = fixture.Result with { FinalResponse = "private partial data", IsPartial = true, };
        using var runtime = fixture.CreateService();
        var chat = CreateChat(workspace, fixture, runtime, new StubPlatformPublisher(RepositoryPlatform.GitHub));
        var context = new ChatContext(workspace.Service.State.Projects.Single().Registration.ProjectStateId, project);
        await Assert.That(() => chat.SendModeAsync(context, ChatModeId.DraftIssue, "Fix release check", null, null,
            CancellationToken.None)).Throws<InvalidOperationException>();
        var snapshot = await chat.ReadAsync(context, CancellationToken.None).ConfigureAwait(false);
        var failure = snapshot.Messages[^1];
        await Assert.That(failure.ActionEvent?.Summary).Contains("no complete Issue draft");
        await Assert.That(failure.Text).DoesNotContain("private partial data");
        await Assert.That(snapshot.Pending.Count).IsEqualTo(0);
    }

    [Test]
    public async Task DraftIssueFiltersVerifiedLabelsAndForwardsTargetBranchAsync()
    {
        using var workspace = new WorkspaceFixture();
        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        var project = await workspace.RegisterAsync().ConfigureAwait(false);

        var runtimeFixture = new RuntimeFixture()
        {
            Result = new(
                RuntimeKind.Codex,
                "model-a",
                "high",
                "sess-label-1",
                "run-label-1",
                AgentRunStatus.Completed,
                false,
                """
                {
                  "action": "draft_issue",
                  "reply": "Prepared Issue with verified labels.",
                  "questions": [],
                  "draft": {
                    "title": "Verify release branch behavior",
                    "body": "## Objective\nFix release check.",
                    "existingIssueNumber": null,
                    "labels": ["BUG", "nonexistent"]
                  }
                }
                """,
                [],
                null),
        };

        using var runtime = runtimeFixture.CreateService();
        var publisher = new StubPlatformPublisher(RepositoryPlatform.GitHub);
        var chat = CreateChat(workspace, runtimeFixture, runtime, publisher);
        var context = new ChatContext(workspace.Service.State.Projects.Single().Registration.ProjectStateId, project);

        var snapshot = await chat.SendModeAsync(
            context,
            ChatModeId.DraftIssue,
            "Fix release check",
            null,
            null,
            CancellationToken.None,
            targetBranch: "release/2.0")
            .ConfigureAwait(false);

        await Assert.That(snapshot.Decisions.Count).IsEqualTo(1);
        var decision = snapshot.Decisions[0];
        await Assert.That(decision.Labels).IsNotNull();
        await Assert.That(decision.Labels!.SequenceEqual(["bug",])).IsTrue();
        await Assert.That(runtimeFixture.LastRequest?.Prompt).Contains("Target branch: release/2.0");

        var approved = await chat.DecideAsync(context, decision.Id, decision.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(approved.Decisions[0].State).IsEqualTo(ChatDecisionState.Completed);
        await Assert.That(publisher.LastLabels).IsNotNull();
        await Assert.That(publisher.LastLabels!.SequenceEqual(["bug",])).IsTrue();
    }

    [Test]
    public async Task AuditBranchStage1ClarifiesDesignChoiceAndForwardsGuidanceToStage2Async()
    {
        using var workspace = new WorkspaceFixture();
        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        var project = await workspace.RegisterAsync().ConfigureAwait(false);

        var runtimeFixture = new RuntimeFixture()
        {
            Result = new(
                RuntimeKind.Codex,
                "gpt-5.4",
                "medium",
                "sess-audit-design",
                "run-audit-1",
                AgentRunStatus.Completed,
                false,
                """
                {
                  "action": "present_plan",
                  "summary": "Found 1 architectural trade-off.",
                  "candidates": [
                    {
                      "key": "A1",
                      "category": "Architecture",
                      "severity": "High",
                      "title": "Replace legacy publisher interface",
                      "problem": "Legacy interface is GitHub-specific.",
                      "evidence": ["src/DevAgents.Application/Projects/IIssuePublisher.cs"],
                      "proposedScope": "Migrate callers.",
                      "existingIssueNumber": null,
                      "recommended": true
                    }
                  ],
                  "selectedKeys": [],
                  "followUpQuestion": "Select candidates to draft:",
                  "clarifyingQuestions": [
                    {
                      "id": "compat",
                      "prompt": "Compatibility approach?",
                      "allowMultiple": false,
                      "options": [
                        { "label": "Keep adapter", "description": "Non-breaking", "isRecommended": true },
                        { "label": "Breaking removal", "description": "Remove directly", "isRecommended": false }
                      ]
                    }
                  ]
                }
                """,
                [],
                null),
        };

        using var runtime = runtimeFixture.CreateService();
        var publisher = new StubPlatformPublisher(RepositoryPlatform.GitHub);
        var chat = CreateChat(workspace, runtimeFixture, runtime, publisher);
        var context = new ChatContext(workspace.Service.State.Projects.Single().Registration.ProjectStateId, project);

        var stage1 = await chat.SendModeAsync(context, ChatModeId.AuditBranch, null, null, null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(stage1.Messages[^1].Questions).IsNotNull();
        await Assert.That(stage1.Messages[^1].Questions!.Count).IsEqualTo(2);

        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = """
                {
                  "drafts": [
                    {
                      "key": "A1",
                      "title": "Replace legacy publisher interface with adapter",
                      "body": "## Objective\nMigrate with compatibility adapter.",
                      "existingIssueNumber": null,
                      "labels": []
                    }
                  ]
                }
                """,
            RunId = "run-audit-2",
        };

        var stage2 = await chat.SendModeAsync(
            context,
            ChatModeId.AuditBranch,
            "- Select candidates to draft:: A1: Replace legacy publisher interface\n- Compatibility approach?: Keep adapter",
            null,
            null,
            CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(stage2.Decisions.Count).IsEqualTo(1);
        await Assert.That(runtimeFixture.LastRequest?.Prompt).Contains("- Compatibility approach?: Keep adapter");

        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = """
                {
                  "action": "draft_issue",
                  "reply": "Revised the Issue draft.",
                  "questions": [],
                  "draft": {
                    "title": "Replace legacy publisher interface with adapter (v2)",
                    "body": "## Objective\nRevised objective.",
                    "existingIssueNumber": null,
                    "labels": [],
                    "milestone": null
                  }
                }
                """,
            RunId = "run-audit-revise",
        };

        var revised = await chat.SendModeAsync(
            context,
            ChatModeId.AuditBranch,
            "Clarify the migration steps.",
            stage2.Decisions[0].Id,
            stage2.Decisions[0].Revision,
            CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(revised.Decisions.Any(item =>
            item.Id == stage2.Decisions[0].Id && item.Revision == 2 && item.State == ChatDecisionState.Pending)).IsTrue();
        await Assert.That(revised.Decisions.Single(item => item.Id == stage2.Decisions[0].Id && item.Revision == 2).Title)
            .IsEqualTo("Replace legacy publisher interface with adapter (v2)");
    }

    [Test]
    public async Task FollowUpIssueIncludesSourceProvenanceAndRelatedIssuesGuidanceAsync()
    {
        using var workspace = new WorkspaceFixture();
        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        var project = await workspace.RegisterAsync().ConfigureAwait(false);

        var runtimeFixture = new RuntimeFixture()
        {
            Result = new(
                RuntimeKind.Codex,
                "model-a",
                "high",
                "sess-followup-1",
                "run-followup-1",
                AgentRunStatus.Completed,
                false,
                """
                {
                  "action": "draft_issue",
                  "reply": "Prepared follow-up Issue.",
                  "questions": [],
                  "draft": {
                    "title": "Follow-up test coverage",
                    "body": "## Objective\nAdd follow-up coverage.\n\n## Related Issues\n- Follow-up to Task &5",
                    "existingIssueNumber": null,
                    "labels": [],
                    "milestone": null
                  }
                }
                """,
                [],
                null),
        };

        using var runtime = runtimeFixture.CreateService();
        var publisher = new StubPlatformPublisher(RepositoryPlatform.GitHub);
        var chat = CreateChat(workspace, runtimeFixture, runtime, publisher, out var managedIssues);
        var issue = (await managedIssues.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Single();
        var issueContext = new ChatContext(workspace.Service.State.Projects.Single().Registration.ProjectStateId, project,
            IssueId: issue.Id);

        await chat.SendModeAsync(issueContext, ChatModeId.FollowUpIssue, "Spin off test coverage", null, null, CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(runtimeFixture.LastRequest?.Prompt).Contains($"Issue #{issue.Source.Issue.Number}");
        await Assert.That(runtimeFixture.LastRequest?.Prompt).Contains("## Related Issues");
    }

    [Test]
    public async Task AuditBranchStage2SupportsGitLabAndUsesIssueAuthorRoleAsync()
    {
        using var workspace = new WorkspaceFixture();
        workspace.RemotePlatform = RepositoryPlatform.GitLab;
        workspace.RemoteFullName = "group/repo";
        workspace.RemoteAddress = "https://gitlab.com/group/repo.git";
        workspace.SetupTreePaths =
        [
            "/README.md",
            ".gitlab/issue_templates/TechnicalDebt.md",
        ];

        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        await workspace.Service.ConnectAsync("fixture-token", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab).ConfigureAwait(false);
        var project = await workspace.Service.RegisterAsync(workspace.Checkout, "origin",
            workspace.Service.State.Connections.Single().Connection.Id, false, CancellationToken.None).ConfigureAwait(false);
        await workspace.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(workspace.Root, ProjectIdentity: project),
            new WorkspaceScopeOverrides(AgentAssignments:
            [
                new(AgentRole.IssueAuthor, Runtime: RuntimeKind.Codex, ModelId: "model-a", ReasoningEffort: "high"),
            ]),
            CancellationToken.None).ConfigureAwait(false);

        var runtimeFixture = new RuntimeFixture()
        {
            Result = new(
                RuntimeKind.Codex,
                "gpt-5.4",
                "medium",
                "sess-audit-gl",
                "run-audit",
                AgentRunStatus.Completed,
                false,
                """
                {
                  "action": "present_plan",
                  "summary": "Found 1 technical issue.",
                  "candidates": [
                    {
                      "key": "A1",
                      "category": "Architecture",
                      "severity": "High",
                      "title": "Unify GitLab Issue drafting",
                      "problem": "GitLab Issue templates are not surfaced.",
                      "evidence": ["src/DevAgents.Application/Projects/ProjectContextMapBuilder.cs"],
                      "proposedScope": "Add GitLab template detection.",
                      "existingIssueNumber": null,
                      "recommended": true
                    }
                  ],
                  "selectedKeys": [],
                  "followUpQuestion": null
                }
                """,
                [],
                null),
        };

        var publisher = new StubPlatformPublisher(RepositoryPlatform.GitLab);
        using var runtime = runtimeFixture.CreateService();
        var chat = CreateChat(workspace, runtimeFixture, runtime, publisher);
        var context = new ChatContext(workspace.Service.State.Projects.Single().Registration.ProjectStateId, project);

        var stage1 = await chat.SendModeAsync(context, ChatModeId.AuditBranch, null, null, null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(stage1.Decisions).IsEmpty();

        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = """
                {
                  "drafts": [
                    {
                      "key": "A1",
                      "title": "Unify GitLab Issue drafting",
                      "body": "## Background\nSurface GitLab templates.\n\n## Acceptance Criteria\n- Templates detected.",
                      "existingIssueNumber": null
                    }
                  ]
                }
                """,
            RunId = "run-audit-draft",
        };

        var stage2 = await chat.SendModeAsync(
            context,
            ChatModeId.AuditBranch,
            "- Select candidates: A1: Unify GitLab Issue drafting",
            null,
            null,
            CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(stage2.Decisions.Count).IsEqualTo(1);
        await Assert.That(stage2.Decisions[0].State).IsEqualTo(ChatDecisionState.Pending);
        await Assert.That(runtimeFixture.LastRequest?.Preference.ModelId).IsEqualTo("model-a");
        await Assert.That(runtimeFixture.LastRequest?.Prompt).Contains(".gitlab/issue_templates/TechnicalDebt.md");
        await Assert.That(runtimeFixture.LastRequest?.Prompt).Contains("Prioritize `Issues`");

        var approved = await chat.DecideAsync(
            context, stage2.Decisions[0].Id, stage2.Decisions[0].Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(approved.Decisions[0].State).IsEqualTo(ChatDecisionState.Completed);
        await Assert.That(publisher.Count).IsEqualTo(1);
    }

    [Test]
    public async Task BuildInteractiveAuthorPromptDefaultsMilestoneToNullUnlessExplicitlyTargetedAsync()
    {
        var prompt = IssueAuthoringPromptBuilder.BuildInteractiveAuthorPrompt(
            RepositoryPlatform.GitHub,
            "owner/repo",
            "development",
            "abc1234",
            "Evidence",
            "None",
            "None",
            "[]",
            "Add a new feature",
            null,
            null,
            allowClarification: true,
            availableMilestones: ["0.1.0", "0.2.0",]);

        await Assert.That(prompt).Contains("return `null` by default so maintainers triage release scope");
        await Assert.That(prompt).Contains("0.1.0, 0.2.0");
    }

    private static ChatService CreateChat(
        WorkspaceFixture workspace,
        RuntimeFixture runtimeFixture,
        DevAgents.Application.Runtimes.RuntimeService runtime,
        IIssuePublisher publisher)
    {
        return CreateChat(workspace, runtimeFixture, runtime, publisher, out _);
    }

    private static ChatService CreateChat(
        WorkspaceFixture workspace,
        RuntimeFixture runtimeFixture,
        DevAgents.Application.Runtimes.RuntimeService runtime,
        IIssuePublisher publisher,
        out ManagedIssueService issuesService)
    {
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
        var taskStore = new FileTaskRepository(Path.Combine(workspace.Root, "taskstate"));
        var tasks = new TaskPreparationService(workspace.Service, taskStore, agents, clock);
        var managedIssues = new FileManagedIssueRepository();
        issuesService = new(workspace.Service, managedIssues, taskStore, agents, clock);
        var chatRoot = Path.Combine(workspace.Root, "chatstate");
        return new(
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
    }

    private sealed class StubPlatformPublisher(RepositoryPlatform platform) : IPlatformIssuePublisher
    {
        private int _nextNumber = 200;

        public RepositoryPlatform Platform
        {
            get
            {
                return platform;
            }
        }

        internal int Count { get; private set; }

        internal IReadOnlyList<string>? LastLabels { get; private set; }

        internal NativeMilestone? LastMilestone { get; private set; }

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
            LastLabels = labels;
            LastMilestone = milestone;
            var baseUrl = platform == RepositoryPlatform.GitLab
                ? $"https://gitlab.com/group/repo/-/issues/{number}"
                : $"https://github.com/owner/repo/issues/{number}";
            return Task.FromResult(new NativeIssue(
                number,
                number,
                title,
                body,
                new Uri(baseUrl),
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