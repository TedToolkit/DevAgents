// -----------------------------------------------------------------------
// <copyright file="ChatServiceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Agents;
using TedToolkit.DevAgents.Application.Authorization;
using TedToolkit.DevAgents.Application.Chat;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Issues;
using TedToolkit.DevAgents.Application.Projects;
using TedToolkit.DevAgents.Application.Runtimes;
using TedToolkit.DevAgents.Application.Tasks;
using TedToolkit.DevAgents.Infrastructure.Chat;
using TedToolkit.DevAgents.Infrastructure.Tasks;

namespace TedToolkit.DevAgents.Tests;

internal sealed class ChatServiceTests
{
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
        var persisted = await store.ReadAsync(context.WorkspaceId, context.Project, CancellationToken.None).ConfigureAwait(false);
        var proposal = persisted.Proposals.Single();
        var authorMessage = persisted.Messages.Single(item => item.Message.Id == proposal.SourceMessageId);
        await Assert.That(authorMessage.Context).IsEqualTo(context);
        await Assert.That(authorMessage.Message.Text).IsEqualTo("Improve tests");

        var otherScope = context with { TaskId = Guid.NewGuid(), };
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

    private sealed class Fixture : IDisposable
    {
        private readonly RuntimeTestClock _clock = new(RuntimeFixture.ObservedAt);

        private readonly RuntimeService _runtimeService;

        private readonly AgentWorkflow _agents;

        private readonly ITaskProjectStore _taskStore;

        private readonly TaskPreparationService _tasks;

        internal Fixture()
        {
            Runtime.Result = Runtime.Result with
            {
                FinalResponse = "{\"title\":\"New issue\",\"body\":\"Details\",\"existingIssueNumber\":null}",
            };
            _runtimeService = Runtime.CreateService(_clock);
            _agents = Runtime.CreateWorkflow(_runtimeService);
            _taskStore = new TaskProjectStore(Path.Combine(Workspace.Root, "taskstate"));
            _tasks = new(Workspace.Service, _taskStore, _agents, _clock);
            Publisher = new(Workspace);
            Chat = CreateChat();
        }

        internal WorkspaceFixture Workspace { get; } = new();

        internal RuntimeFixture Runtime { get; } = new();

        internal ControlledPublisher Publisher { get; }

        internal ChatService Chat { get; }

        internal ChatService CreateChat()
        {
            return new(Workspace.Service, new ChatProjectStore(Path.Combine(Workspace.Root, "chatstate")), _taskStore, _tasks,
                _agents, new IssueWorkflow(_agents), Publisher, _clock);
        }

        internal async Task<ChatContext> OpenAsync()
        {
            var project = await Workspace.RegisterAsync().ConfigureAwait(false);
            return new(Workspace.Service.State.Manifest!.WorkspaceId, project);
        }

        internal async Task<ChatDecision> PrepareIssueAsync(ChatContext context)
        {
            var snapshot = await Chat.SendAsync(context, "Improve tests", ChatIntent.PrepareIssue, null, null, CancellationToken.None)
                .ConfigureAwait(false);
            return snapshot.Decisions[^1];
        }

        public void Dispose()
        {
            _runtimeService.Dispose();
            Workspace.Dispose();
        }
    }

    private sealed class ControlledPublisher(WorkspaceFixture workspace) : IGitHubIssuePublisher
    {
        internal int Writes { get; private set; }

        internal bool Ambiguous { get; set; }

        internal bool CreateBeforeAmbiguousFailure { get; set; }

        internal bool Reject { get; set; }

        internal string? Title { get; private set; }

        internal string? Body { get; private set; }

        internal OwnerApprovalReceipt? Receipt { get; private set; }

        public Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
            CancellationToken cancellationToken)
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