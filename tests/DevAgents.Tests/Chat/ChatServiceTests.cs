// -----------------------------------------------------------------------
// <copyright file="ChatServiceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Runtimes;
using DevAgents.Application.Tasks;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Chat;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class ChatServiceTests
{
    [Test]
    public async Task SampleTasksDoNotShareAdmittedTaskOrChatStateAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var observation = fixture.Workspace.Service.State.Projects.Single();
        var source = observation.Issues.Issues.Single();
        fixture.Runtime.Result = TaskPreparationServiceTests.PrepareAsyncTests.CreateRuntime(source).Result;
        var admitted = await fixture.Tasks.PrepareAsync(context.Project, [source.Reference,], false, CancellationToken.None)
            .ConfigureAwait(false);
        var initialRuns = fixture.Runtime.RunCalls;
        var previews = new TaskPreviewStore(fixture.TaskStore);
        var sampleService = new SampleTaskService(fixture.Workspace.Service, fixture.Tasks,
            previews, TimeProvider.System);
        var sample = await sampleService.PrepareAsync(context.Project, [source.Reference,], false, CancellationToken.None)
            .ConfigureAwait(false);
        var view = await sampleService.ReadAsync(context.Project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(view.Tasks.Count).IsEqualTo(admitted.TaskIds.Count + sample.TaskIds.Count);
        await Assert.That(view.Tasks.Where(item => sample.TaskIds.Contains(item.Task.Id)).All(item => item.IsSample)).IsTrue();

        var sampleId = sample.TaskIds[0];
        await sampleService.ControlAsync(context.Project, sampleId, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);
        var real = await fixture.Tasks.ReadAsync(context.Project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(real.Tasks.Single().Task.Id).IsEqualTo(admitted.TaskIds.Single());
        await Assert.That(real.Tasks.Single().Status).IsEqualTo(PreparedTaskStatus.Backlog);

        var chat = fixture.CreateChat(previews);
        var taskScope = context with { TaskId = sampleId, };
        var preparationScope = context with { PreparationId = sample.Id, };
        await Assert.That(() => chat.SendAsync(taskScope, "Sample question", ChatIntent.Discuss, null, null, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => chat.SendAsync(preparationScope, "Sample guidance", ChatIntent.Discuss,
                null, null, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => fixture.Chat.ReadAsync(taskScope, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That((await fixture.Chat.ReadAsync(preparationScope, CancellationToken.None).ConfigureAwait(false)).Messages)
            .IsEmpty();
        await Assert.That(fixture.Runtime.RunCalls).IsEqualTo(initialRuns);

        var anotherSample = await previews.GenerateAsync(observation.Registration, [source,], false, fixture.Workspace.Checkout,
            TimeProvider.System.GetUtcNow(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(anotherSample.TaskIds.All(id => id < 0 && !sample.TaskIds.Contains(id))).IsTrue();

        var previewFile = Path.Combine(fixture.Workspace.Checkout, ".devagents", "tasks", "preview.json");
        await File.WriteAllTextAsync(previewFile, "{", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => chat.SendAsync(preparationScope, "Stale sample scope", ChatIntent.Discuss,
                null, null, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That((await chat.ReadAsync(preparationScope, CancellationToken.None).ConfigureAwait(false)).Messages).IsEmpty();
        var admittedScope = context with { PreparationId = admitted.Id, };
        await Assert.That((await chat.ReadAsync(admittedScope, CancellationToken.None).ConfigureAwait(false)).Messages).IsEmpty();
        var admittedOnly = await sampleService.ReadAsync(context.Project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(admittedOnly.Tasks.Single().Task.Id).IsEqualTo(admitted.TaskIds.Single());
        await Assert.That(() => sampleService.ControlAsync(context.Project, sampleId, TaskControlAction.Cancel, CancellationToken.None))
            .Throws<System.Text.Json.JsonException>();
        await sampleService.QueueAsync(context.Project, admitted.TaskIds.Single(), CancellationToken.None).ConfigureAwait(false);
        var admittedAfter = await fixture.Tasks.ReadAsync(context.Project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(admittedAfter.Tasks.Single().Task.QueueOrder).IsNotNull();
    }

    [Test]
    public async Task StructuredChatReplyAndTabScopedContextsPersistAndIsolateAsync()
    {
        using var fixture = new Fixture();
        var baseContext = await fixture.OpenAsync().ConfigureAwait(false);
        fixture.Runtime.Result = fixture.Runtime.Result with
        {
            FinalResponse = """
                {
                  "reply": "Which review scope should we focus on?",
                  "questions": [
                    {
                      "id": "scope",
                      "prompt": "Choose a review focus",
                      "allowMultiple": false,
                      "options": [
                        { "label": "Latest candidate", "description": "Inspect the newest PR revision.", "isRecommended": true },
                        { "label": "All open findings", "description": null, "isRecommended": false }
                      ]
                    }
                  ]
                }
                """,
        };

        var tasksTab = baseContext with { Tab = ChatTabKind.Tasks, };
        var settingsTab = baseContext with { Tab = ChatTabKind.Settings, };
        var snapshot = await fixture.Chat.SendAsync(tasksTab, "Check current tasks", ChatIntent.Discuss, null, null,
            CancellationToken.None).ConfigureAwait(false);

        await Assert.That(snapshot.Messages.Count).IsEqualTo(2);
        var reply = snapshot.Messages[^1];
        await Assert.That(reply.Text).IsEqualTo("Which review scope should we focus on?");
        await Assert.That(reply.Questions).IsNotNull();
        await Assert.That(reply.Questions!.Count).IsEqualTo(1);
        await Assert.That(reply.Questions[0].Options[0].IsRecommended).IsTrue();
        await Assert.That(reply.Questions[0].AllowCustomAnswer).IsTrue();

        var settingsSnapshot = await fixture.Chat.ReadAsync(settingsTab, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(settingsSnapshot.Messages).IsEmpty();

        fixture.Runtime.Result = fixture.Runtime.Result with { FinalResponse = "Plain text fallback reply", };
        var aggTasks = new AggregateChatScope(Tab: ChatTabKind.Tasks);
        var aggSnapshot = await fixture.Chat.SendAggregateAsync(aggTasks, "How are tasks looking?", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(aggSnapshot.Messages.Count).IsEqualTo(2);
        await Assert.That(aggSnapshot.Messages[^1].Text).IsEqualTo("Plain text fallback reply");
        await Assert.That(aggSnapshot.Messages[^1].Questions).IsNull();

        var aggDefault = await fixture.Chat.ReadAggregateAsync(new AggregateChatScope(), CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(aggDefault.Messages).IsEmpty();
    }

    [Test]
    public async Task InvalidTabOrCombinedItemAndTabContextIsRejectedAsync()
    {
        using var fixture = new Fixture();
        var baseContext = await fixture.OpenAsync().ConfigureAwait(false);
        var combined = baseContext with { IssueId = 1, Tab = ChatTabKind.Tasks, };
        await Assert.That(() => fixture.Chat.ReadAsync(combined, CancellationToken.None))
            .Throws<InvalidOperationException>();
        var invalidReview = baseContext with { ReviewId = 0, };
        await Assert.That(() => fixture.Chat.ReadAsync(invalidReview, CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ChatServiceUsesInterfaceLanguageFromAppearanceServiceAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        using var appearance = new AppearanceFixture().CreateService();
        await appearance.SetPreferenceAsync(new AppearancePreference(AppearanceLanguage.SimplifiedChinese),
            CancellationToken.None).ConfigureAwait(false);

        var chat = fixture.CreateChat(appearance: appearance);
        fixture.Runtime.Result = fixture.Runtime.Result with { FinalResponse = "好的，我先看下。", };
        await chat.SendAsync(context, "Hello", ChatIntent.Discuss, null, null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(fixture.Runtime.LastRequest?.Prompt).Contains("zh-CN");

        await chat.SendAggregateAsync(new AggregateChatScope(), "Hello", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(fixture.Runtime.LastRequest?.Prompt).Contains("zh-CN");
    }

    [Test]
    public async Task ApprovedIssuePublicationEmitsStructuredActionEventAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var decision = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        var decided = await fixture.Chat.DecideAsync(context, decision.Id, decision.Revision, true,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(decided.Decisions.Single().State).IsEqualTo(ChatDecisionState.Completed);
        var eventMessage = decided.Messages[^1];
        await Assert.That(eventMessage.ActionEvent).IsNotNull();
        await Assert.That(eventMessage.ActionEvent!.Kind).IsEqualTo(ChatEventKind.Success);
        await Assert.That(eventMessage.ActionEvent.TargetLabel).IsEqualTo("#2");
        await Assert.That(eventMessage.ActionEvent.TargetUrl).IsNotNull();
    }

    [Test]
    public async Task ProjectApprovalResumesAfterPushFailureAndHandsOffOnceAsync()
    {
        using var fixture = new Fixture();
        var workspace = fixture.Workspace;
        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        await workspace.Service.ConnectAsync("test-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var scope = new AggregateChatScope(workspace.Root);
        var connection = workspace.Service.State.Connections.Single().Connection;
        var destination = new ProjectDestination(connection, workspace.Root, "owner", "linkcheck", true, "develop", "tools/linkcheck");
        fixture.Runtime.Result = fixture.Runtime.Result with
        {
            FinalResponse = """
                {"reply":"Review the starter.","questions":[],"suggestedModeSwitch":null,
                "project":{"brief":"CLI link checker","files":[{"path":"README.md","content":"Run the checker."},
                {"path":"main.py","content":"print('hello')"}]}}
                """,
        };
        var result = await fixture.Chat.PlanProjectAsync(scope, destination, "Link checker", CancellationToken.None)
            .ConfigureAwait(false);
        var review = result.Messages[^1];
        await Assert.That(review.LaunchPlan?.Name).IsEqualTo("linkcheck");
        await Assert.That(review.Text).Contains("owner/linkcheck");
        await Assert.That(review.Text).Contains("develop");
        await Assert.That(review.LaunchPlan?.Checkout).IsEqualTo(Path.Combine(workspace.Root, "tools", "linkcheck"));
        await Assert.That(workspace.CreatedRepositories).IsEqualTo(0);
        await Assert.That(() => fixture.Chat.ConfirmProjectAsync(scope, Guid.NewGuid(), CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(workspace.CreatedRepositories).IsEqualTo(0);

        workspace.InterruptUpload = true;
        await Assert.That(() => fixture.Chat.ConfirmProjectAsync(scope, review.Id, CancellationToken.None)).Throws<IOException>();
        await Assert.That(workspace.CreatedRepositories).IsEqualTo(1);
        workspace.InterruptUpload = false;
        var reopened = fixture.CreateChat();
        var revised = await reopened.PlanProjectAsync(scope, destination, "Revise intro", CancellationToken.None)
            .ConfigureAwait(false);
        destination = destination with { DefaultBranch = "feature/initial", };
        var edited = await reopened.ReviewProjectDestinationAsync(scope, revised.Messages[^1].Id, destination, CancellationToken.None)
            .ConfigureAwait(false);
        var revision = edited.Messages[^1];
        await Assert.That(revision.LaunchPlan?.OperationId).IsEqualTo(review.Id);
        await Assert.That(revision.LaunchPlan?.RepositoryId).IsEqualTo(workspace.Repository.Id);
        await Assert.That(() => reopened.ConfirmProjectAsync(scope, review.Id, CancellationToken.None))
            .Throws<InvalidOperationException>();
        workspace.InterruptAfterCommit = true;
        await Assert.That(() => reopened.ConfirmProjectAsync(scope, revision.Id, CancellationToken.None)).Throws<IOException>();
        var progress = await reopened.ReadAggregateAsync(scope, CancellationToken.None).ConfigureAwait(false);
        var checkpoint = progress.Messages[^1].LaunchPlan!;
        await Assert.That(checkpoint.ApprovedRevision).IsEqualTo("approved-revision");
        workspace.InterruptAfterCommit = false;
        var resumed = await reopened.PlanProjectAsync(scope, destination, "Update the docs", CancellationToken.None)
            .ConfigureAwait(false);
        var retry = resumed.Messages[^1];
        await Assert.That(retry.LaunchPlan?.ApprovedAt).IsEqualTo(checkpoint.ApprovedAt);
        await Assert.That(retry.LaunchPlan?.ApprovedRevision).IsEqualTo(checkpoint.ApprovedRevision);
        workspace.InterruptBranchSetup = true;
        await Assert.That(() => reopened.ConfirmProjectAsync(scope, retry.Id, CancellationToken.None)).Throws<IOException>();
        var published = await reopened.ReadAggregateAsync(scope, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(published.Messages[^1].LaunchPlan!.Published).IsTrue();
        await Assert.That(workspace.ProjectUploads).IsEqualTo(3);
        workspace.InterruptBranchSetup = false;
        var created = await fixture.CreateChat().ConfirmProjectAsync(scope, retry.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(workspace.CreatedRepositories).IsEqualTo(1);
        await Assert.That(workspace.ProjectUploads).IsEqualTo(3);
        await Assert.That(workspace.Repository.DefaultBranch).IsEqualTo(destination.DefaultBranch);
        var context = new ChatContext(workspace.Service.State.Manifest!.Projects.Single().ProjectStateId, created.Project);
        var project = await reopened.ReadAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(project.Messages.Single().Text).Contains("CLI link checker");
        await Assert.That(project.Messages.Single().Text).Contains("main.py");
        await Assert.That(project.Messages.Single().Text).Contains("Private");
        await Assert.That(() => reopened.ConfirmProjectAsync(scope, review.Id, CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ProjectPlanningKeepsGroupAndRootBriefsSeparateAsync()
    {
        using var fixture = new Fixture();
        var workspace = fixture.Workspace;
        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        await workspace.Service.ConnectAsync("test-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var account = workspace.Service.State.Connections.Single().Connection;
        var root = new AggregateChatScope();
        var workspacePath = workspace.Service.State.Root!;
        var group = new AggregateChatScope(workspacePath, account.Provider,
            RepositoryIdentity.ServerLabel(account.Provider, account.ApiBaseUri), "team");
        var options = await fixture.Chat.GetProjectLocationsAsync(root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(options.Roots).Contains(workspacePath);
        var location = new ProjectDestination(account, workspacePath, "owner", "cli", true, "main", "cli");
        fixture.Runtime.Result = fixture.Runtime.Result with { FinalResponse = "What should it print?", };
        await fixture.Chat.PlanProjectAsync(root, location, "Report downloads", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => fixture.Chat.PlanProjectAsync(group, location, "Summarize logs", CancellationToken.None))
            .Throws<InvalidOperationException>();
        var scoped = location with { NamespacePath = "team", };
        await fixture.Chat.PlanProjectAsync(group, scoped, "Summarize logs", CancellationToken.None).ConfigureAwait(false);
        await fixture.Chat.PlanProjectAsync(group, scoped, "List warnings", CancellationToken.None).ConfigureAwait(false);
        var prompt = fixture.Runtime.LastRequest!.Prompt;
        await Assert.That(prompt).Contains("Summarize logs");
        await Assert.That(prompt).Contains("List warnings");
        await Assert.That(prompt).DoesNotContain("Report downloads");
        await Assert.That(workspace.CreatedRepositories).IsEqualTo(0);
    }

    [Test]
    public async Task ProjectPlanningRequiresOwnerSettingsAndIgnoresRuntimeDestinationOverridesAsync()
    {
        using var fixture = new Fixture();
        var workspace = fixture.Workspace;
        var scope = new AggregateChatScope(workspace.Root);
        await Assert.That(() => fixture.Chat.SendAggregateModeAsync(scope, ChatModeId.PlanProject, "A CLI", CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(fixture.Runtime.RunCalls).IsEqualTo(0);
        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        await workspace.Service.ConnectAsync("test-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var account = workspace.Service.State.Connections.Single().Connection;
        var destination = new ProjectDestination(account, workspace.Root, "owner", "example", true, "release/v1", "apps/cli");
        fixture.Runtime.Result = fixture.Runtime.Result with
        {
            FinalResponse = """
                {"reply":"Review the files.","questions":[],"suggestedModeSwitch":null,
                "project":{"workspace":99,"owner":"untrusted","isPrivate":false,"name":"other","defaultBranch":"master",
                "brief":"A CLI","files":[{"path":"README.md","content":"Usage"},{"path":"src/main.py","content":"print(1)"}]}}
                """,
        };
        var snapshot = await fixture.Chat.PlanProjectAsync(scope, destination, "A CLI", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(snapshot.Messages[^1].LaunchPlan?.Destination).IsEqualTo(destination);
        await Assert.That(snapshot.Messages[^1].Text).Contains("release/v1");
        await Assert.That(snapshot.Messages[^1].Text).Contains("owner/example");
        await Assert.That(fixture.Runtime.LastRequest?.Prompt).DoesNotContain(workspace.Root);
        var calls = fixture.Runtime.RunCalls;
        var changed = destination with { IsPrivate = false, DefaultBranch = "trunk", RelativePath = "bin/example", };
        var updated = await fixture.Chat.ReviewProjectDestinationAsync(scope, snapshot.Messages[^1].Id, changed, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(updated.Messages[^1].LaunchPlan?.Destination).IsEqualTo(changed);
        var starter = snapshot.Messages[^1].LaunchPlan!.Files;
        await Assert.That(updated.Messages[^1].LaunchPlan?.Files).IsEquivalentTo(starter);
        await Assert.That(fixture.Runtime.RunCalls).IsEqualTo(calls);
        await Assert.That(() => fixture.Chat.ConfirmProjectAsync(scope, snapshot.Messages[^1].Id, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(fixture.Runtime.WriteRunCalls).IsEqualTo(0);
        await Assert.That(workspace.CreatedRepositories).IsEqualTo(0);
    }

    [Test]
    public async Task ApplicationChatDoesNotRequireOrReuseAProjectConversationAsync()
    {
        using var fixture = new Fixture();
        var scope = new AggregateChatScope();
        fixture.Runtime.Result = fixture.Runtime.Result with { FinalResponse = "Root discussion response.", };
        var response = await fixture.Chat.SendAggregateAsync(scope, "Discuss DevAgents", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(response.Messages.Select(message => message.Text).ToArray())
            .IsEquivalentTo(["Discuss DevAgents", "Root discussion response.",]);
        await Assert.That(fixture.Workspace.Service.State.Root).IsNull();
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);
        var project = await fixture.OpenAsync().ConfigureAwait(false);
        await Assert.That((await fixture.Chat.ReadAsync(project, CancellationToken.None).ConfigureAwait(false)).Messages).IsEmpty();
        var reopened = await fixture.CreateChat().ReadAggregateAsync(scope, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened.Messages.Count).IsEqualTo(2);
        await fixture.Chat.ClearAggregateAsync(scope, CancellationToken.None).ConfigureAwait(false);
        await Assert.That((await fixture.Chat.ReadAggregateAsync(scope, CancellationToken.None).ConfigureAwait(false)).Messages).IsEmpty();
    }

    /// <summary>Allows GitLab Project discussion and Issue drafting/publication through the platform publisher.</summary>
    [Test]
    public async Task GitLabProjectChatSupportsDiscussionAndIssuePublicationAsync()
    {
        using var fixture = new Fixture();
        var workspace = fixture.Workspace;
        workspace.RemotePlatform = RepositoryPlatform.GitLab;
        workspace.RemoteFullName = "group/sub/repo";
        workspace.RemoteAddress = "https://gitlab.com/group/sub/repo.git";
        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        await workspace.Service.ConnectAsync("fixture-token", true, null, CancellationToken.None, null,
            RepositoryPlatform.GitLab).ConfigureAwait(false);
        var project = await workspace.Service.RegisterAsync(workspace.Checkout, "origin",
            workspace.Service.State.Connections.Single().Connection.Id, false, CancellationToken.None).ConfigureAwait(false);
        var context = new ChatContext(workspace.Service.State.Projects.Single().Registration.ProjectStateId, project);
        fixture.Runtime.Result = fixture.Runtime.Result with { FinalResponse = "Discuss the registered GitLab repository.", };
        var discussion = await fixture.Chat.SendAsync(context, "Discuss the repository", ChatIntent.Discuss, null, null,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(discussion.Messages[^1].Text).IsEqualTo("Discuss the registered GitLab repository.");

        fixture.Runtime.Result = fixture.Runtime.Result with
        {
            FinalResponse = """
                {
                  "action": "draft_issue",
                  "reply": "Prepared a GitLab Issue draft.",
                  "questions": [],
                  "draft": {
                    "title": "Improve GitLab tests",
                    "body": "Add end-to-end coverage.",
                    "existingIssueNumber": null
                  }
                }
                """,
        };
        var prepared = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        await Assert.That(prepared.State).IsEqualTo(ChatDecisionState.Pending);
        var approved = await fixture.Chat.DecideAsync(context, prepared.Id, prepared.Revision, true,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(approved.Decisions.Single(item => item.Id == prepared.Id).State).IsEqualTo(ChatDecisionState.Completed);
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(1);
    }

    [Test]
    public async Task ClearingChatStartsNewScopedConversationAndPreservesOtherScopesAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var issue = (await fixture.ManagedIssues.ReadAsync(context.Project, CancellationToken.None).ConfigureAwait(false)).Single();
        var issueContext = context with { IssueId = issue.Id, };
        fixture.Runtime.Result = fixture.Runtime.Result with { FinalResponse = "Acknowledged.", };
        await fixture.Chat.SendAsync(context, "Unique prior project conversation", ChatIntent.Discuss, null, null,
            CancellationToken.None).ConfigureAwait(false);
        await fixture.Chat.SendAsync(issueContext, "Keep this Issue conversation", ChatIntent.Discuss, null, null,
            CancellationToken.None).ConfigureAwait(false);

        var cleared = await fixture.Chat.ClearAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(cleared.Messages).IsEmpty();
        var persisted = await fixture.Chat.ReadAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(persisted.Messages).IsEmpty();
        var otherScope = await fixture.Chat.ReadAsync(issueContext, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(otherScope.Messages.Count).IsEqualTo(2);

        var next = await fixture.Chat.SendAsync(context, "New conversation", ChatIntent.Discuss, null, null,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(next.Messages.Count).IsEqualTo(2);
        await Assert.That(fixture.Runtime.LastRequest!.Prompt).DoesNotContain("Unique prior project conversation");
    }

    /// <summary>Keeps Task Chat focused after the real approval refreshes both selected Task and preparation records.</summary>
    [Test]
    public async Task DesktopTaskApprovalKeepsItsConversationAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var source = fixture.Workspace.Service.State.Projects.Single().Issues.Issues.Single();
        fixture.Runtime.Result = TaskPreparationServiceTests.PrepareAsyncTests.CreateRuntime(source).Result;
        var preparation = await fixture.Tasks.PrepareAsync(context.Project, [source.Reference,], false, CancellationToken.None)
            .ConfigureAwait(false);
        var original = (await fixture.TaskStore.ReadAsync(context.WorkspaceId, context.Project, fixture.Workspace.Checkout,
            CancellationToken.None).ConfigureAwait(false)).Tasks.Single();
        var definition = original.Current with { Revision = 2, Objective = "Implement the result with explicit validation", };
        fixture.Runtime.Result = fixture.Runtime.Result with
        {
            FinalResponse = JsonSerializer.Serialize(definition, PlannerJsonContext.Default.TaskDefinition),
        };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(fixture.Chat, fixture.RuntimeSettings,
                fixture.Workspace.Service, appearance, fixture.Tasks,
                chatModes: new ChatModeRegistry());
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                model.Browser.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(model.Browser.PreparationRequests)
                        || model.Browser.PreparationRequests.All(item => item.Request.Id != preparation.Id))
                    {
                        return;
                    }

                    loaded.TrySetResult();
                };
                await model.Browser.OpenFolderAsync(fixture.Workspace.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Workspace.Service.State.Projects.Single());
                var taskDataLoaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                model.Browser.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(WorkspaceBrowserViewModel.PreparationRequests)
                        || model.Browser.PreparationRequests.All(item => item.Request.Id != preparation.Id))
                    {
                        return;
                    }

                    taskDataLoaded.TrySetResult();
                };
                await model.Browser.RefreshTaskDataAsync().ConfigureAwait(true);

                // Progressive workspace refreshes can supersede this read. Wait for the visible data from the surviving read.
                if (model.Browser.PreparationRequests.All(item => item.Request.Id != preparation.Id))
                {
                    await taskDataLoaded.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                }

                model.Browser.SelectedProjectTab = 1;
                Dispatcher.UIThread.RunJobs();
                var browser = window.GetVisualDescendants().OfType<WorkspaceBrowserView>().Single();
                var taskList = browser.FindControl<ItemsControl>("TaskList")!;
                await Assert.That(taskList.Bounds.Height > 50).IsTrue();
                window.UpdateLayout();
                var taskTitle = taskList.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "TaskTitleButton");
                taskTitle.Command!.Execute(taskTitle.CommandParameter);
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.ChatScope?.TaskId).IsEqualTo(original.Id);

                model.Prompt = "Clarify validation";
                await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.ReviseTask).ConfigureAwait(true);
                var send = window.FindControl<Button>("SendChatButton")!;
                await ((IAsyncRelayCommand)send.Command!).ExecuteAsync(send.CommandParameter).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                var expand = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Name == "ExpandChatDecisionButton");
                expand.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                var dialog = (ChatMessageReaderDialog)window.ActiveOverlay!;
                var approve = dialog.FindControl<Button>("ApproveButton")!;
                await ((IAsyncRelayCommand)approve.Command!).ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.ProjectTasks.Single().Task.Current.Revision).IsEqualTo(2);
                await Assert.That(model.ChatScope?.TaskId).IsEqualTo(original.Id);
                await Assert.That(model.ChatDecisions.Single().Decision.State).IsEqualTo(ChatDecisionState.Completed);
                await Assert.That(model.PendingDecisionCount).IsEqualTo(0);
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Uses actual Desktop commands and a real ChatService to revise, approve and display a published native Issue.</summary>
    [Test]
    public async Task DesktopIssueApprovalPublishesAndRefreshesAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(fixture.Chat, fixture.RuntimeSettings,
                fixture.Workspace.Service, appearance, fixture.Tasks,
                chatModes: new ChatModeRegistry());
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Workspace.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Workspace.Service.State.Projects.Single());
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                model.Prompt = "Improve verification";
                await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.DraftIssue).ConfigureAwait(true);
                var send = window.FindControl<Button>("SendChatButton")!;
                await ((IAsyncRelayCommand)send.Command!).ExecuteAsync(send.CommandParameter).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                var initial = model.ChatDecisions.Single().Decision;
                await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);

                var expandForRevise = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Name == "ExpandChatDecisionButton" && button.IsEffectivelyVisible);
                expandForRevise.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                var reviseDialog = (ChatMessageReaderDialog)window.ActiveOverlay!;
                var revise = reviseDialog.FindControl<Button>("ReviseButton")!;
                revise.Command!.Execute(null);
                fixture.Runtime.Result = fixture.Runtime.Result with
                {
                    FinalResponse = """{"title":"Revised verification","body":"Include acceptance criteria.","existingIssueNumber":null}""",
                };
                model.Prompt = "Add acceptance criteria";
                await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                var proposal = model.ChatDecisions.Single(item => item.Decision.State == ChatDecisionState.Pending).Decision;
                await Assert.That(proposal.Id).IsEqualTo(initial.Id);
                await Assert.That(proposal.Revision).IsEqualTo(2);
                await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);
                var expandForApprove = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Name == "ExpandChatDecisionButton"
                        && button.IsEffectivelyVisible
                        && button.DataContext is DevAgents.Desktop.Models.ChatDecisionItem { CanDecide: true, });
                expandForApprove.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                var approveDialog = (ChatMessageReaderDialog)window.ActiveOverlay!;
                var approve = approveDialog.FindControl<Button>("ApproveButton")!;
                await ((IAsyncRelayCommand)approve.Command!).ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(fixture.Publisher.Writes).IsEqualTo(1);
                await Assert.That(fixture.Publisher.Body).IsEqualTo(proposal.Markdown);
                await Assert.That(model.PendingDecisionCount).IsEqualTo(0);
                await Assert.That(model.ChatScope).IsEqualTo(context);
                var completed = model.ChatDecisions.Single(item => item.Decision.State == ChatDecisionState.Completed).Decision;
                await Assert.That(completed.Issue?.Number).IsEqualTo(2);
                await Assert.That(model.Browser.SelectedProject!.Issues.Issues.Any(item => item.Issue.Number == 2)).IsTrue();
                await Assert.That(window.GetVisualDescendants().OfType<Button>().Any(button =>
                    button.Name == "OpenPublishedIssueButton" && button.IsEffectivelyVisible && button.IsEnabled)).IsTrue();
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Persists the exact Issue proposal and converges concurrent approvals on one native reference.</summary>
    [Test]
    public async Task ApprovalPublishesExactPreviewOnceAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var pending = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        await Assert.That(pending.State).IsEqualTo(ChatDecisionState.Pending);
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);

        var reopened = fixture.CreateChat();
        var persisted = await reopened.ReadAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(persisted.Decisions.Single()).IsEqualTo(pending);
        var results = await Task.WhenAll(reopened.DecideAsync(context, pending.Id, pending.Revision, true, CancellationToken.None),
            fixture.Chat.DecideAsync(context, pending.Id, pending.Revision, true, CancellationToken.None)).ConfigureAwait(false);

        await Assert.That(fixture.Publisher.Writes).IsEqualTo(1);
        await Assert.That(pending.Markdown.EndsWith(fixture.Publisher.Body!, StringComparison.Ordinal)).IsTrue();
        await Assert.That(fixture.Publisher.Title).IsEqualTo(pending.Title);
        await Assert.That(fixture.Publisher.Receipt?.PayloadDigest)
            .IsEqualTo(IssuePublication.PayloadDigest(fixture.Publisher.Title!, fixture.Publisher.Body!));
        await Assert.That(results.All(result => result.Decisions.Single().State == ChatDecisionState.Completed)).IsTrue();
        await Assert.That(results[0].Decisions.Single().Issue?.Number).IsEqualTo(2);
    }

    [Test]
    public async Task ReplacingTheConnectionGenerationInvalidatesAnIssueApprovalAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var pending = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        var previous = (await fixture.Workspace.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false))
            .Connections.Single();
        await fixture.Workspace.Service.ConnectAsync("test-token", true, previous.Id, CancellationToken.None).ConfigureAwait(false);
        var replacement = (await fixture.Workspace.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false))
            .Connections.Single();
        await Assert.That(replacement.CredentialId).IsNotEqualTo(previous.CredentialId);
        var result = await fixture.Chat.DecideAsync(context, pending.Id, pending.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.Decisions.Single().State).IsEqualTo(ChatDecisionState.Stale);
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);
    }

    /// <summary>Rejecting a current card and trying to approve a superseded revision cannot publish.</summary>
    [Test]
    public async Task RejectedAndSupersededCardsCannotPublishAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var pending = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        fixture.Runtime.Result = fixture.Runtime.Result with
        {
            FinalResponse = "{\"title\":\"Revised issue\",\"body\":\"Revised details\",\"existingIssueNumber\":null}",
        };
        var revised = await fixture.Chat.SendAsync(context, "Revise the scope", ChatIntent.ReviseProposal, pending.Id, pending.Revision,
            CancellationToken.None).ConfigureAwait(false);
        var current = revised.Decisions.MaxBy(item => item.Revision)!;
        await Assert.That(current.Id).IsEqualTo(pending.Id);
        await Assert.That(current.Revision).IsEqualTo(2);
        await Assert.That(revised.Decisions[0].State).IsEqualTo(ChatDecisionState.Superseded);
        await Assert.That(() => fixture.Chat.DecideAsync(context, pending.Id, pending.Revision, true, CancellationToken.None))
            .ThrowsException();
        await fixture.Chat.DecideAsync(context, current.Id, current.Revision, false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => fixture.Chat.DecideAsync(context, current.Id, current.Revision, true, CancellationToken.None))
            .ThrowsException();
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);
    }

    /// <summary>Relevant committed guidance changes stale the decision; a branch commit change with unchanged guidance does not.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task IssueContextDriftIsOperationSpecificAsync(bool guidanceChanged)
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var pending = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        fixture.Workspace.TargetRevisionOverride = new('f', 40);
        if (guidanceChanged)
        {
            fixture.Workspace.GuidanceTextOverride = "Different committed project intent.";
        }

        var result = await fixture.Chat.DecideAsync(context, pending.Id, pending.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.Decisions.Single().State)
            .IsEqualTo(guidanceChanged ? ChatDecisionState.Stale : ChatDecisionState.Completed);
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(guidanceChanged ? 0 : 1);
    }

    /// <summary>Reconciles a possibly sent operation after reopen using its exact marker without a second send.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AmbiguousPublicationNeverRepeatsAsync(bool nativeIssueCreated)
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var pending = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        fixture.Publisher.Ambiguous = true;
        fixture.Publisher.CreateBeforeAmbiguousFailure = nativeIssueCreated;
        var uncertain = await fixture.Chat.DecideAsync(context, pending.Id, pending.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(uncertain.Decisions.Single().State).IsEqualTo(ChatDecisionState.Reconcile);

        var reopened = fixture.CreateChat();
        var observed = await reopened.RetryAsync(context, pending.Id, pending.Revision, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(observed.Decisions.Single().State)
            .IsEqualTo(nativeIssueCreated ? ChatDecisionState.Completed : ChatDecisionState.Reconcile);
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(1);
    }

    /// <summary>Holds a fresh approval for the same objective while an earlier publication may already have succeeded.</summary>
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task FreshApprovalCannotRepeatUncertainPublicationAsync(bool otherWorkspace, bool copiedCheckout)
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var original = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        using var second = otherWorkspace ? new Fixture(Path.Combine(fixture.Workspace.Root, "chatstate")) : null;
        var requester = second ?? fixture;
        var requesterContext = context;
        if (second is not null)
        {
            requesterContext = copiedCheckout ? await second.CopyFromAsync(fixture).ConfigureAwait(false)
                : await second.OpenAsync().ConfigureAwait(false);
            await Assert.That(requesterContext.WorkspaceId == context.WorkspaceId).IsEqualTo(copiedCheckout);
        }

        fixture.Publisher.Ambiguous = true;
        await fixture.Chat.DecideAsync(context, original.Id, original.Revision, true, CancellationToken.None).ConfigureAwait(false);
        var delayedIssue = new NativeIssue(92, 2, fixture.Publisher.Title!, fixture.Publisher.Body,
            new Uri("https://github.com/owner/repo/issues/2"), "open", null, [], [], null, RuntimeFixture.ObservedAt);
        fixture.Publisher.Ambiguous = false;

        var fresh = await requester.PrepareIssueAsync(requesterContext).ConfigureAwait(false);
        var blocked = await requester.Chat.DecideAsync(requesterContext, fresh.Id, fresh.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        var decision = blocked.Decisions.Single(item => item.Id == fresh.Id);
        await Assert.That(decision.State).IsEqualTo(copiedCheckout ? ChatDecisionState.Stale : ChatDecisionState.Failed);
        if (copiedCheckout)
        {
            await Assert.That(decision.Diagnostic).Contains("An earlier checkout owns this project's publication history.");
        }

        await Assert.That(fixture.Publisher.Writes + (second?.Publisher.Writes ?? 0)).IsEqualTo(1);

        fixture.Workspace.Issues = [.. fixture.Workspace.Issues, delayedIssue,];
        if (second is not null)
        {
            second.Workspace.Issues = [.. second.Workspace.Issues, delayedIssue,];
        }

        var recovered = await fixture.CreateChat().RetryAsync(context, original.Id, original.Revision, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(recovered.Decisions.Single(item => item.Id == original.Id).Issue?.Id).IsEqualTo(delayedIssue.Id);
        if (!copiedCheckout)
        {
            var reused = await requester.Chat.RetryAsync(requesterContext, fresh.Id, fresh.Revision, CancellationToken.None)
                .ConfigureAwait(false);
            await Assert.That(reused.Decisions.Single(item => item.Id == fresh.Id).Issue?.Id).IsEqualTo(delayedIssue.Id);
        }

        await Assert.That(fixture.Publisher.Writes + (second?.Publisher.Writes ?? 0)).IsEqualTo(1);
    }

    [Test]
    public async Task LegacyGuidScopedPublicationRemainsVisibleToReconciliationAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var pending = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        fixture.Publisher.Ambiguous = true;
        await fixture.Chat.DecideAsync(context, pending.Id, pending.Revision, true, CancellationToken.None).ConfigureAwait(false);
        var current = Path.Combine(fixture.Workspace.Checkout, ".devagents", "conversations", "state.json");
        var legacy = JsonNode.Parse(await File.ReadAllTextAsync(current, CancellationToken.None).ConfigureAwait(false))!;
        var legacyWorkspace = Guid.NewGuid();
        var legacyTask = Guid.NewGuid();
        legacy["workspaceId"] = legacyWorkspace.ToString();
        var decision = legacy["proposals"]![0]!["decision"]!;
        decision["context"]!["workspaceId"] = legacyWorkspace.ToString();
        decision["context"]!["taskId"] = legacyTask.ToString();
        var legacyRoot = Path.Combine(fixture.Workspace.Root, "legacy-chat");
        var folder = Path.Combine(legacyRoot, legacyWorkspace.ToString("N"));
        Directory.CreateDirectory(folder);
        var key = ChatProjectData.Digest(FormattableString.Invariant(
            $"{context.Project.Provider}|{context.Project.ApiBaseUri.AbsoluteUri}|{context.Project.RepositoryId}"));
        await File.WriteAllTextAsync(Path.Combine(folder, key + ".json"), legacy.ToJsonString(), CancellationToken.None)
            .ConfigureAwait(false);
        var store = new ChatProjectStore(legacyRoot);
        var claim = await store.ClaimPublicationAsync(context.Project, CancellationToken.None).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var unresolved = await store.FindUnresolvedPublicationAsync(context.Project, IssuePublication.GoalMarker("Improve tests"),
            pending.Title, "another approved operation", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(unresolved).IsEqualTo(pending.Id);
    }

    [Test]
    public async Task RepositoryLocalPublicationLocationsMigrateToPendingIntentLedgerAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var pending = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        fixture.Publisher.Ambiguous = true;
        await fixture.Chat.DecideAsync(context, pending.Id, pending.Revision, true, CancellationToken.None).ConfigureAwait(false);
        var key = ChatProjectData.Digest(FormattableString.Invariant(
            $"{context.Project.Provider}|{context.Project.ApiBaseUri.AbsoluteUri}|{context.Project.RepositoryId}"));
        var root = Path.Combine(fixture.Workspace.Root, "chatstate");
        var path = Path.Combine(root, "publication", key + ".json");
        var locations = new Dictionary<Guid, string>() { [context.WorkspaceId] = fixture.Workspace.Checkout, };
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(locations, ChatProjectJsonContext.Default.PublicationLocations),
            CancellationToken.None).ConfigureAwait(false);
        var store = new ChatProjectStore(root);
        var claim = await store.ClaimPublicationAsync(context.Project, CancellationToken.None).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var goal = IssuePublication.GoalMarker("Improve tests");
        var unresolved = await store.FindUnresolvedPublicationAsync(context.Project, goal, pending.Title, "another operation",
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(unresolved).IsEqualTo(pending.Id);
        var ledger = JsonSerializer.Deserialize(await File.ReadAllTextAsync(path, CancellationToken.None).ConfigureAwait(false),
            ChatProjectJsonContext.Default.PendingIssuePublicationArray)!;
        await Assert.That(ledger.Single().DecisionId).IsEqualTo(pending.Id);
        await store.ResolvePublicationAsync(context.Project, ledger.Single().OperationMarker, CancellationToken.None).ConfigureAwait(false);
        var resolved = await store.FindUnresolvedPublicationAsync(context.Project, goal, pending.Title, "another operation",
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(resolved).IsNull();
    }

    /// <summary>An explicit relink preserves the owning uncertain publication and permits reconciliation at the new checkout.</summary>
    [Test]
    public async Task RelinkedCheckoutReconcilesItsOriginalPublicationAsync()
    {
        using var fixture = new Fixture();
        var workspace = fixture.Workspace;
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var proposal = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        fixture.Publisher.Ambiguous = true;
        var uncertain = await fixture.Chat.DecideAsync(context, proposal.Id, proposal.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(uncertain.Decisions.Single().State).IsEqualTo(ChatDecisionState.Reconcile);
        var source = Path.Combine(workspace.Checkout, ".devagents", "conversations", "state.json");
        var original = await File.ReadAllTextAsync(source, CancellationToken.None).ConfigureAwait(false);
        var chatRoot = Path.Combine(workspace.Root, "chatstate");
        using var copy = new Fixture(chatRoot);
        var copiedContext = await copy.CopyFromAsync(fixture).ConfigureAwait(false);
        await Assert.That(copiedContext).IsEqualTo(context);
        var copiedClaim = await new ChatProjectStore(chatRoot).ClaimProjectAsync(context.WorkspaceId, context.Project,
            copy.Workspace.Checkout, CancellationToken.None).ConfigureAwait(false);
        await using (copiedClaim.ConfigureAwait(false))
        {
            var previous = copiedClaim.Data.Proposals.Single();
            var failed = previous with { Decision = previous.Decision with { State = ChatDecisionState.Failed, }, };
            await copiedClaim.WriteAsync(copiedClaim.Data with { Proposals = [failed,], }, CancellationToken.None)
                .ConfigureAwait(false);
        }

        var replacement = Path.Combine(workspace.Root, "replacement");
        Directory.CreateDirectory(replacement);
        var connection = workspace.Service.State.Connections.Single().Connection.Id;
        await workspace.Service.RegisterAsync(replacement, "origin", connection, true, CancellationToken.None).ConfigureAwait(false);
        fixture.Publisher.Ambiguous = false;
        var fresh = await copy.PrepareIssueAsync(copiedContext).ConfigureAwait(false);
        var blocked = await copy.Chat.DecideAsync(copiedContext, fresh.Id, fresh.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        var decision = blocked.Decisions.Single(item => item.Id == fresh.Id);
        await Assert.That(decision.State).IsEqualTo(ChatDecisionState.Stale);
        await Assert.That(decision.Diagnostic).Contains("The replacement checkout is missing unresolved publication history.");
        await Assert.That(copy.Publisher.Writes).IsEqualTo(0);
        var delayedIssue = new NativeIssue(92, 2, fixture.Publisher.Title!, fixture.Publisher.Body,
            new Uri("https://github.com/owner/repo/issues/2"), "open", null, [], [], null, RuntimeFixture.ObservedAt);
        workspace.Issues = [.. workspace.Issues, delayedIssue,];

        var result = await fixture.CreateChat().RetryAsync(context, proposal.Id, proposal.Revision, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.Decisions.Single().State).IsEqualTo(ChatDecisionState.Completed);
        await Assert.That(result.Decisions.Single().Issue?.Id).IsEqualTo(delayedIssue.Id);
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(1);
        await Assert.That(await File.ReadAllTextAsync(source, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(original);
    }

    /// <summary>Project Chat history is shared by direct and ancestor views and preserved during an explicit relink.</summary>
    [Test]
    public async Task ConversationSurvivesViewChangesAndRelinkAsync()
    {
        using var fixture = new Fixture();
        var workspace = fixture.Workspace;
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        fixture.Runtime.Result = fixture.Runtime.Result with { FinalResponse = "Keep the project history.", };
        var original = await fixture.Chat.SendAsync(context, "Discuss the result", ChatIntent.Discuss, null, null,
            CancellationToken.None).ConfigureAwait(false);
        var source = Path.Combine(workspace.Checkout, ".devagents", "conversations", "state.json");
        var content = await File.ReadAllTextAsync(source, CancellationToken.None).ConfigureAwait(false);

        await workspace.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await workspace.Service.OpenAsync(workspace.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(workspace.Service.State.Projects.Single().Registration.ProjectStateId).IsEqualTo(context.WorkspaceId);
        var direct = await fixture.CreateChat().ReadAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(direct.Messages.SequenceEqual(original.Messages)).IsTrue();

        await workspace.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        var replacement = Path.Combine(workspace.Root, "replacement");
        Directory.CreateDirectory(replacement);
        var connection = workspace.Service.State.Connections.Single().Connection.Id;
        await workspace.Service.RegisterAsync(replacement, "origin", connection, true, CancellationToken.None).ConfigureAwait(false);
        var relinked = await fixture.CreateChat().ReadAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(relinked.Messages.SequenceEqual(original.Messages)).IsTrue();
        var destination = Path.Combine(replacement, ".devagents", "conversations", "state.json");
        await Assert.That(await File.ReadAllTextAsync(destination, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(content);
        await Assert.That(await File.ReadAllTextAsync(source, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(content);
    }

    /// <summary>Existing installation-scoped Chat state migrates byte-for-byte when its legacy project is opened.</summary>
    [Test]
    public async Task MigratesLegacyConversationWithoutChangingItsHistoryAsync()
    {
        using var fixture = new Fixture();
        var workspace = fixture.Workspace;
        var connection = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new("https://api.github.com/"), 7, "owner");
        var project = new RepositoryIdentity(connection.Provider, connection.ApiBaseUri, 42);
        var registration = new ProjectRegistration(project, connection.Id, 3, "owner/repo", "main", "repo", "origin", null,
            IssueIntakeRule.Default, 60);
        var context = new ChatContext(Guid.NewGuid(), project);
        await workspace.WriteLegacyManifestAsync(new(1, context.WorkspaceId, [registration,], [connection,]), CancellationToken.None)
            .ConfigureAwait(false);
        workspace.StoreLegacyGitHubToken(connection.Id, "test-token");
        var message = new ChatMessage(Guid.NewGuid(), RuntimeFixture.ObservedAt, "Owner", "Existing decision context");
        var data = ChatProjectData.Empty(context.WorkspaceId, project) with { Messages = [new(context, message),], };
        var nativeIdentity = FormattableString.Invariant($"{project.Provider}|{project.ApiBaseUri.AbsoluteUri}|{project.RepositoryId}");
        var key = ChatProjectData.Digest(nativeIdentity);
        var legacy = Path.Combine(workspace.Root, "chatstate", context.WorkspaceId.ToString("N"), key + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
        var content = JsonSerializer.Serialize(data, ChatProjectJsonContext.Default.ChatProjectData);
        await File.WriteAllTextAsync(legacy, content, CancellationToken.None).ConfigureAwait(false);

        await workspace.Service.OpenAsync(workspace.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(workspace.Service.State.Projects.Single().Registration.ProjectStateId).IsEqualTo(context.WorkspaceId);
        var reopened = await fixture.CreateChat().ReadAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened.Messages.Single()).IsEqualTo(message);
        var local = Path.Combine(workspace.Checkout, ".devagents", "conversations", "state.json");
        await Assert.That(await File.ReadAllTextAsync(local, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(content);
        await Assert.That(await File.ReadAllTextAsync(legacy, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(content);
    }

    /// <summary>Rejects corrupted approval and completion state instead of showing a false decision on reopen.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InvalidPersistedDecisionCannotReopenAsync(bool completed)
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var proposal = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        if (completed)
        {
            await fixture.Chat.DecideAsync(context, proposal.Id, proposal.Revision, true, CancellationToken.None).ConfigureAwait(false);
        }

        var file = Path.Combine(fixture.Workspace.Checkout, ".devagents", "conversations", "state.json");
        var node = JsonNode.Parse(await File.ReadAllTextAsync(file, CancellationToken.None).ConfigureAwait(false))!;
        if (completed)
        {
            node["proposals"]![0]!["decision"]!["issue"] = null;
        }
        else
        {
            node["proposals"]![0]!["approvedAt"] = DateTimeOffset.UtcNow;
        }

        var corrupted = node.ToJsonString();
        await File.WriteAllTextAsync(file, corrupted, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => fixture.CreateChat().ReadAsync(context, CancellationToken.None)).Throws<InvalidDataException>();
        await Assert.That(await File.ReadAllTextAsync(file, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(corrupted);
    }

    /// <summary>Prevents persistence of another registered Connection's credential in a matching native Issue's metadata.</summary>
    [Test]
    public async Task NativeDuplicateMetadataCannotPersistCredentialAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        fixture.Workspace.AccountId = 8;
        await fixture.Workspace.Service.ConnectAsync("other-connection-credential", true, null, CancellationToken.None)
            .ConfigureAwait(false);
        fixture.Workspace.AccountId = 7;
        var proposal = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        var duplicate = new NativeIssue(92, 2, proposal.Title, "Existing result", new Uri("https://github.com/owner/repo/issues/2"),
            "open", null, [], [new(3, "other-connection-credential", "123456"),], null, RuntimeFixture.ObservedAt);
        fixture.Workspace.Issues = [.. fixture.Workspace.Issues, duplicate,];
        var result = await fixture.Chat.DecideAsync(context, proposal.Id, proposal.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.Decisions.Single().State).IsEqualTo(ChatDecisionState.Stale);
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);
        var file = Path.Combine(fixture.Workspace.Checkout, ".devagents", "conversations", "state.json");
        await Assert.That(await File.ReadAllTextAsync(file, CancellationToken.None).ConfigureAwait(false))
            .DoesNotContain("other-connection-credential");
    }

    /// <summary>Reopens a Task proposal and admits it only under the original Connection authority.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ChatTaskRevisionAdmitsExactApprovedDefinitionAsync(bool reconnect)
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var source = fixture.Workspace.Service.State.Projects.Single().Issues.Issues.Single();
        fixture.Runtime.Result = TaskPreparationServiceTests.PrepareAsyncTests.CreateRuntime(source).Result;
        await fixture.Tasks.PrepareAsync(context.Project, [source.Reference,], true, CancellationToken.None).ConfigureAwait(false);
        var projectStateId = fixture.Workspace.Service.State.Projects.Single().Registration.ProjectStateId;
        var original = (await fixture.TaskStore.ReadAsync(projectStateId, context.Project, fixture.Workspace.Checkout,
            CancellationToken.None)
            .ConfigureAwait(false)).Tasks.Single();
        var definition = original.Current with { Revision = 2, Objective = "Implement the result with explicit validation", };
        fixture.Runtime.Result = fixture.Runtime.Result with
        {
            FinalResponse = JsonSerializer.Serialize(definition, PlannerJsonContext.Default.TaskDefinition),
        };
        var scope = context with { TaskId = original.Id, };
        var proposed = await fixture.Chat.SendAsync(scope, "Clarify validation", ChatIntent.ReviseTask, null, null,
            CancellationToken.None).ConfigureAwait(false);
        var pending = proposed.Decisions.Single();
        await Assert.That(pending.State).IsEqualTo(ChatDecisionState.Pending);
        var reopened = fixture.CreateChat();
        var stored = await reopened.ReadAsync(scope, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(stored.Decisions.Single()).IsEqualTo(pending);
        if (reconnect)
        {
            var previous = (await fixture.Workspace.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false))
                .Connections.Single();
            await fixture.Workspace.Service.ConnectAsync("test-token", true, previous.Id, CancellationToken.None).ConfigureAwait(false);
            var replacement = (await fixture.Workspace.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false))
                .Connections.Single();
            await Assert.That(replacement.CredentialId).IsNotEqualTo(previous.CredentialId);
        }

        var approved = await reopened.DecideAsync(scope, pending.Id, pending.Revision, true, CancellationToken.None).ConfigureAwait(false);
        var updated = await fixture.TaskStore.ReadAsync(projectStateId, context.Project, fixture.Workspace.Checkout,
            CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(updated.Tasks.Single().Id).IsEqualTo(original.Id);
        if (reconnect)
        {
            await Assert.That(approved.Decisions.Single().State).IsEqualTo(ChatDecisionState.Stale);
            await Assert.That(updated.Tasks.Single().Revisions.Count).IsEqualTo(1);
            await Assert.That(updated.RevisionReceipts?.Count ?? 0).IsEqualTo(0);
            return;
        }

        await Assert.That(approved.Decisions.Single().State).IsEqualTo(ChatDecisionState.Completed);
        await Assert.That(updated.Tasks.Single().Revisions.Count).IsEqualTo(2);
        await Assert.That(VerifiedTaskAdmission.DefinitionDigest(updated.Tasks.Single().Current))
            .IsEqualTo(VerifiedTaskAdmission.DefinitionDigest(definition));
        await Assert.That(updated.RevisionReceipts!.Single().ProposalId).IsEqualTo(pending.Id);
    }

    /// <summary>Permits a retry of a provider-confirmed non-mutation but does not publish through the Agent author.</summary>
    [Test]
    public async Task DefiniteProviderRejectionAllowsRetryAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var pending = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        fixture.Publisher.Reject = true;
        var rejected = await fixture.Chat.DecideAsync(context, pending.Id, pending.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(rejected.Decisions.Single().State).IsEqualTo(ChatDecisionState.Failed);
        fixture.Publisher.Reject = false;
        var completed = await fixture.CreateChat().RetryAsync(context, pending.Id, pending.Revision, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(completed.Decisions.Single().State).IsEqualTo(ChatDecisionState.Completed);
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(2);
    }

    /// <summary>Reuses the existing native goal marker across local proposal requests without another model turn or write.</summary>
    [Test]
    public async Task ExistingGoalReusesNativeReferenceAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var pending = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        await fixture.Chat.DecideAsync(context, pending.Id, pending.Revision, true, CancellationToken.None).ConfigureAwait(false);
        var reused = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        await Assert.That(reused.State).IsEqualTo(ChatDecisionState.Completed);
        await Assert.That(reused.Issue?.Number).IsEqualTo(2);
        await Assert.That(fixture.Runtime.RunCalls).IsEqualTo(1);
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(1);
    }

    /// <summary>Rejects incomplete model authoring and known credential input without publication.</summary>
    [Test]
    public async Task UntrustedOutputAndCredentialInputDoNotPublishAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        fixture.Runtime.Result = fixture.Runtime.Result with
        {
            FinalResponse = "{\"title\":\"Bad\",\"body\":\"devagents:operation:spoof\",\"existingIssueNumber\":null}",
        };
        await Assert.That(() => fixture.PrepareIssueAsync(context)).ThrowsException();
        await Assert.That(() => fixture.Chat.SendAsync(context, "test-token", ChatIntent.Discuss, null, null, CancellationToken.None))
            .ThrowsException();
        var persisted = await fixture.Chat.ReadAsync(context, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(persisted.Decisions.Count).IsEqualTo(0);
        await Assert.That(persisted.Messages.Any(item => item.Text.Contains("test-token", StringComparison.Ordinal))).IsFalse();
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);
    }

    /// <summary>Supplies relevant conversation history and rejects decisions submitted from another Chat scope.</summary>
    [Test]
    public async Task IssueAuthorMaintainsScopedHistoryAndApprovalAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var proposalResult = fixture.Runtime.Result;
        fixture.Runtime.Result = proposalResult with { FinalResponse = "Retain existing repository behavior.", };
        await fixture.Chat.SendAsync(context, "Discuss the desired result.", ChatIntent.Discuss, null, null, CancellationToken.None)
            .ConfigureAwait(false);
        fixture.Runtime.Result = proposalResult;
        var pending = await fixture.PrepareIssueAsync(context).ConfigureAwait(false);
        await Assert.That(fixture.Runtime.LastRequest?.Prompt).Contains("Discuss the desired result.");
        await Assert.That(fixture.Runtime.LastRequest?.Prompt).Contains("Retain existing repository behavior.");

        var store = new ChatProjectStore(Path.Combine(fixture.Workspace.Root, "chatstate"));
        var persisted = await store.ReadProjectAsync(context.WorkspaceId, context.Project, fixture.Workspace.Checkout,
            CancellationToken.None).ConfigureAwait(false);
        var proposal = persisted.Proposals.Single();
        var authorMessage = persisted.Messages.Single(item => item.Message.Id == proposal.SourceMessageId);
        await Assert.That(authorMessage.Context).IsEqualTo(context);
        await Assert.That(authorMessage.Message.Text).IsEqualTo("Improve tests");

        var otherScope = context with { TaskId = int.MaxValue, };
        await Assert.That(() => fixture.Chat.DecideAsync(otherScope, pending.Id, pending.Revision, true, CancellationToken.None))
            .ThrowsException();
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);
        fixture.Runtime.Result = proposalResult with { FinalResponse = "Other conversation.", };
        await fixture.Chat.SendAsync(context, "Different topic", ChatIntent.Discuss, null, null, CancellationToken.None)
            .ConfigureAwait(false);
        var result = await fixture.Chat.DecideAsync(context, pending.Id, pending.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.Decisions.Single().State).IsEqualTo(ChatDecisionState.Completed);
    }

    [Test]
    public async Task IssueChatRevisesTheManagedDefinitionInItsOwnDurableScopeAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var issue = (await fixture.ManagedIssues.ReadAsync(context.Project, CancellationToken.None).ConfigureAwait(false)).Single();
        var draft = new IssueDefinitionDraft("Clarified requirement", "Implement the result", "The native Issue requests work.",
            ["Implement the result",], [], [new("requirement", "Implement the result", "main"),],
            [new("criterion", "requirement", "Result is implemented", "Verify the result", TaskCriterionKind.Outcome),], []);
        fixture.Runtime.Result = fixture.Runtime.Result with
        {
            FinalResponse = JsonSerializer.Serialize(draft, IssueDefinitionJsonContext.Default.IssueDefinitionDraft),
        };
        var issueScope = context with { IssueId = issue.Id, };
        var snapshot = await fixture.Chat.SendAsync(issueScope, "Clarify the exact result.", ChatIntent.AnalyzeIssueDefinition,
            null, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(snapshot.Messages.Count).IsEqualTo(2);
        await Assert.That(snapshot.Messages[^1].Text).Contains("#1 Issue Definition revision 1");
        var current = (await fixture.ManagedIssues.ReadAsync(context.Project, CancellationToken.None).ConfigureAwait(false)).Single();
        await Assert.That(current.Current!.Provenance.Guidance).IsEqualTo("Clarify the exact result.");
        var reopened = fixture.CreateChat();
        await Assert.That((await reopened.ReadAsync(context, CancellationToken.None).ConfigureAwait(false)).Messages.Count).IsEqualTo(0);
        await Assert.That((await reopened.ReadAsync(issueScope, CancellationToken.None).ConfigureAwait(false)).Messages)
            .IsEquivalentTo(snapshot.Messages);
        await fixture.Workspace.Service.OpenAsync(fixture.Workspace.Checkout, CancellationToken.None).ConfigureAwait(false);
        var alternateWorkspace = issueScope with { WorkspaceId = fixture.Workspace.Service.State.Manifest!.WorkspaceId, };
        var sameConversation = await reopened.ReadAsync(alternateWorkspace, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(sameConversation.Context).IsEqualTo(issueScope);
        await Assert.That(sameConversation.Messages).IsEquivalentTo(snapshot.Messages);
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);
    }

    [Test]
    public async Task IssueScopedApprovalRejectsARevisedDefinitionAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var issue = (await fixture.ManagedIssues.ReadAsync(context.Project, CancellationToken.None).ConfigureAwait(false)).Single();
        var issueScope = context with { IssueId = issue.Id, };
        var proposalResult = fixture.Runtime.Result;
        var draft = new IssueDefinitionDraft("Clarified requirement", "Implement the result", "The native Issue requests work.",
            ["Implement the result",], [], [new("requirement", "Implement the result", "main"),],
            [new("criterion", "requirement", "Result is implemented", "Verify the result", TaskCriterionKind.Outcome),], []);
        var analysisResult = proposalResult with
        {
            FinalResponse = JsonSerializer.Serialize(draft, IssueDefinitionJsonContext.Default.IssueDefinitionDraft),
        };
        fixture.Runtime.Result = analysisResult;
        await fixture.ManagedIssues.AnalyzeAsync(context.Project, issue.Id, "Initial guidance", CancellationToken.None)
            .ConfigureAwait(false);
        fixture.Runtime.Result = proposalResult;
        var pending = await fixture.PrepareIssueAsync(issueScope).ConfigureAwait(false);
        fixture.Runtime.Result = analysisResult;
        var revised = await fixture.ManagedIssues.AnalyzeAsync(context.Project, issue.Id, "Revised guidance", CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(revised.Current!.Version).IsEqualTo(2);
        var result = await fixture.Chat.DecideAsync(issueScope, pending.Id, pending.Revision, true, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result.Decisions.Single().State).IsEqualTo(ChatDecisionState.Stale);
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);
    }

    [Test]
    public async Task DiscussResolvesTypedProjectObjectsBeforeDispatchAsync()
    {
        using var fixture = new Fixture();
        var context = await fixture.OpenAsync().ConfigureAwait(false);
        var issue = (await fixture.ManagedIssues.ReadAsync(context.Project, CancellationToken.None).ConfigureAwait(false)).Single();
        await fixture.ManagedIssues.ObserveReviewAsync(context.Project, 201, 12, new Uri("https://github.com/owner/repo/pull/12"),
            "candidate", CancellationToken.None).ConfigureAwait(false);
        fixture.Runtime.Result = fixture.Runtime.Result with { FinalResponse = "Discuss the observed work.", };
        await fixture.Chat.SendAsync(context, "Compare #1 and !1.", ChatIntent.Discuss, null, null, CancellationToken.None)
            .ConfigureAwait(false);
        var prompt = fixture.Runtime.LastRequest!.Prompt;
        await Assert.That(prompt).Contains("#1 = owner/repo/#1");
        await Assert.That(prompt).Contains(issue.Source.Issue.Title);
        await Assert.That(prompt).Contains("!1 = owner/repo/!1");
        await Assert.That(prompt).Contains("https://github.com/owner/repo/pull/12");
        await Assert.That(fixture.Publisher.Writes).IsEqualTo(0);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly RuntimeTestClock _clock = new(RuntimeFixture.ObservedAt);

        private readonly AgentWorkflow _agents;

        private readonly string _chatRoot;

        internal Fixture(string? chatRoot = null)
        {
            Runtime.Result = Runtime.Result with
            {
                FinalResponse = "{\"title\":\"New issue\",\"body\":\"Details\",\"existingIssueNumber\":null}",
            };
            RuntimeSettings = Runtime.CreateService(_clock);
            _agents = Runtime.CreateWorkflow(RuntimeSettings);
            _chatRoot = chatRoot ?? Path.Combine(Workspace.Root, "chatstate");
            TaskStore = new(Path.Combine(Workspace.Root, "taskstate"));
            Tasks = new(Workspace.Service, TaskStore, _agents, _clock);
            ManagedIssues = new(Workspace.Service, new FileManagedIssueRepository(), TaskStore, _agents, _clock);
            Publisher = new(Workspace);
            Chat = CreateChat();
        }

        internal WorkspaceFixture Workspace { get; } = new();

        internal RuntimeFixture Runtime { get; } = new();

        internal RuntimeService RuntimeSettings { get; }

        internal ControlledPublisher Publisher { get; }

        internal ChatService Chat { get; }

        internal FileTaskRepository TaskStore { get; }

        internal TaskPreparationService Tasks { get; }

        internal ManagedIssueService ManagedIssues { get; }

        internal ChatService CreateChat(TaskPreviewStore? previews = null, IAppearanceService? appearance = null)
        {
            return new(Workspace.Service, new ChatProjectStore(_chatRoot), TaskStore, Tasks,
                _agents, new IssueWorkflow(_agents), Publisher, _clock, ManagedIssues,
                new ProjectObjectResolver(Workspace.Service, Tasks, ManagedIssues), previews, null, appearance);
        }

        internal async Task<ChatContext> OpenAsync()
        {
            var project = await Workspace.RegisterAsync().ConfigureAwait(false);
            return new(Workspace.Service.State.Manifest!.Projects.Single().ProjectStateId, project);
        }

        internal async Task<ChatContext> CopyFromAsync(Fixture source)
        {
            await Workspace.InspectAsync(Workspace.Root, Workspace.Checkout, CancellationToken.None).ConfigureAwait(false);
            var connection = (await source.Workspace.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false))
                .Connections.Single();
            var claim = await Workspace.CatalogStore.ClaimAsync(CancellationToken.None).ConfigureAwait(false);
            await using (claim.ConfigureAwait(false))
            {
                await claim.WriteAsync(claim.Catalog with { Connections = [connection,], }, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            await Workspace.SaveAsync(connection.CredentialId, "test-token", true, CancellationToken.None).ConfigureAwait(false);
            foreach (var relative in new[] { ".gitignore", "project.json", "issues/repository.json", "conversations/state.json", })
            {
                var destination = Path.Combine(Workspace.Checkout, ".devagents", relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(Path.Combine(source.Workspace.Checkout, ".devagents", relative), destination);
            }

            await Workspace.Service.OpenAsync(Workspace.Root, CancellationToken.None).ConfigureAwait(false);
            var registration = Workspace.Service.State.Projects.Single().Registration;
            return new(registration.ProjectStateId, registration.Identity);
        }

        internal async Task<ChatDecision> PrepareIssueAsync(ChatContext context)
        {
            var snapshot = await Chat.SendAsync(context, "Improve tests", ChatIntent.PrepareIssue, null, null, CancellationToken.None)
                .ConfigureAwait(false);
            return snapshot.Decisions[^1];
        }

        public void Dispose()
        {
            RuntimeSettings.Dispose();
            Workspace.Dispose();
        }
    }

    private sealed class ControlledPublisher(WorkspaceFixture workspace) : IIssuePublisher
    {
        internal int Writes { get; private set; }

        internal bool Ambiguous { get; set; }

        internal bool CreateBeforeAmbiguousFailure { get; set; }

        internal bool Reject { get; set; }

        internal string? Title { get; private set; }

        internal string? Body { get; private set; }

        internal OwnerApprovalReceipt? Receipt { get; private set; }

        public Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
            CancellationToken cancellationToken, IReadOnlyList<string>? labels = null, NativeMilestone? milestone = null)
        {
            Writes++;
            Title = title;
            Body = body;
            Receipt = receipt;
            if (Reject)
            {
                throw new IssuePublicationRejectedException("Controlled provider refusal.");
            }

            var issue = new NativeIssue(92, 2, title, body, new Uri("https://github.com/owner/repo/issues/2"),
                "open", null, [], [], null, RuntimeFixture.ObservedAt);
            if (!Ambiguous || CreateBeforeAmbiguousFailure)
            {
                workspace.Issues = [.. workspace.Issues, issue,];
            }

            if (Ambiguous)
            {
                throw new IOException("Controlled uncertain native response.");
            }

            return Task.FromResult(issue);
        }
    }
}