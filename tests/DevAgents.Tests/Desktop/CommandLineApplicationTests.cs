// -----------------------------------------------------------------------
// <copyright file="CommandLineApplicationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.EntryPoints;

namespace DevAgents.Tests;

internal sealed class CommandLineApplicationTests
{
    /// <summary>Recognizes only the established CLI shapes.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task OnlyExactCommandShapesAreHandledAsync()
    {
        await Assert.That(CommandLineApplication.CanHandle(["--check-codex",])).IsTrue();
        await Assert.That(CommandLineApplication.CanHandle(["--analyze", "workspace", "prompt",])).IsTrue();
        await Assert.That(CommandLineApplication.CanHandle(["--create-issue", "GitHub", "url", "project", "token", "workspace", "goal",]))
            .IsTrue();
        await Assert.That(CommandLineApplication.CanHandle([])).IsFalse();
        await Assert.That(CommandLineApplication.CanHandle(["--unknown",])).IsFalse();
        await Assert.That(CommandLineApplication.CanHandle(["--analyze", "workspace",])).IsFalse();
        await Assert.That(CommandLineApplication.CanHandle(["--resolve-reference", "workspace", "owner/repo/#1",])).IsTrue();
        await Assert.That(CommandLineApplication.CanHandle(["--resolve-reference", "workspace", "owner/repo", "&1",])).IsTrue();
        await Assert.That(CommandLineApplication.CanHandle(["--resolve-reference", "workspace",])).IsFalse();
    }

    /// <summary>Queries subscription state without using an Agent slot.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task CheckingSubscriptionDoesNotDispatchAnAgentAsync()
    {
        var fixture = new RuntimeFixture();
        fixture.Snapshot = fixture.Snapshot with
        {
            Usage = fixture.Snapshot.Usage with { OrdinaryUsageAllowed = null, PaidFallbackExcluded = false, },
        };
        using var runtime = fixture.CreateService();
        using var workspace = new WorkspaceFixture();
        var application = new CommandLineApplication(runtime, fixture.CreateWorkflow(runtime), workspace.Service, new CapturedChat());
        var output = new StringWriter();
        await using var outputLifetime = output.ConfigureAwait(false);
        var error = new StringWriter();
        await using var errorLifetime = error.ConfigureAwait(false);
        var result = await application.RunAsync(["--check-codex",], output, error, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("Codex: Connected");
        await Assert.That(output.ToString()).Contains("Included-only execution cannot be established");
        await Assert.That(error.ToString()).IsEqualTo("");
        await Assert.That(fixture.RunCalls).IsEqualTo(0);
    }

    /// <summary>Preserves the established exit status of read-only analysis.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments(false, 0)]
    [Arguments(true, 1)]
    public async Task AnalysisExitCodeReflectsCompletenessAsync(bool partial, int expected)
    {
        var fixture = new RuntimeFixture();
        fixture.Result = fixture.Result with { IsPartial = partial, };
        using var runtime = fixture.CreateService();
        using var workspace = new WorkspaceFixture();
        var application = new CommandLineApplication(runtime, fixture.CreateWorkflow(runtime), workspace.Service, new CapturedChat());
        var output = new StringWriter();
        await using var outputLifetime = output.ConfigureAwait(false);
        var error = new StringWriter();
        await using var errorLifetime = error.ConfigureAwait(false);
        var result = await application.RunAsync(
                ["--analyze", Environment.CurrentDirectory, "Review",], output, error, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(result).IsEqualTo(expected);
        await Assert.That(fixture.RunCalls).IsEqualTo(1);
        await Assert.That(output.ToString()).Contains("MCP passenger/workspace: Completed");
        await Assert.That(error.ToString()).IsEqualTo("");
    }

    /// <summary>Submits the issue objective to registered Project Chat and never performs a decision.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task IssueCommandSubmitsPendingWithoutApprovalAsync()
    {
        var fixture = new RuntimeFixture();
        using var runtime = fixture.CreateService();
        using var workspace = new WorkspaceFixture();
        var project = await workspace.RegisterAsync().ConfigureAwait(false);
        var projectStateId = workspace.Service.State.Projects.Single().Registration.ProjectStateId;
        var chat = new CapturedChat();
        var application = new CommandLineApplication(runtime, fixture.CreateWorkflow(runtime), workspace.Service, chat);
        string[] args = ["--create-issue", "GitHub", "https://api.github.com/", "owner/repo", "ATTACKER_TOKEN", workspace.Root, "goal",];
        var output = new StringWriter();
        await using var outputLifetime = output.ConfigureAwait(false);
        var error = new StringWriter();
        await using var errorLifetime = error.ConfigureAwait(false);
        var result = await application.RunAsync(args, output, error, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result).IsEqualTo(0);
        await Assert.That(chat.Context).IsEqualTo(new ChatContext(projectStateId, project));
        await Assert.That(chat.Text).IsEqualTo("goal");
        await Assert.That(chat.Intent).IsEqualTo(ChatIntent.PrepareIssue);
        await Assert.That(output.ToString()).Contains(chat.DecisionId.ToString());
        await Assert.That(output.ToString()).Contains("Desktop Chat");
        await Assert.That(output.ToString()).DoesNotContain("ATTACKER_TOKEN");
        await Assert.That(error.ToString()).IsEqualTo("");
    }

    /// <summary>Requires registration before a CLI issue submission and never invokes Chat for a mismatched destination.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task UnregisteredDestinationCannotSubmitAsync()
    {
        var fixture = new RuntimeFixture();
        using var runtime = fixture.CreateService();
        using var workspace = new WorkspaceFixture();
        await workspace.RegisterAsync().ConfigureAwait(false);
        var chat = new CapturedChat();
        var application = new CommandLineApplication(runtime, fixture.CreateWorkflow(runtime), workspace.Service, chat);
        string[] args = ["--create-issue", "GitLab", "https://gitlab.example/api/v4/", "group/project", "TOKEN", workspace.Root, "goal",];
        var output = new StringWriter();
        await using var outputLifetime = output.ConfigureAwait(false);
        var error = new StringWriter();
        await using var errorLifetime = error.ConfigureAwait(false);
        var result = await application.RunAsync(args, output, error, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result).IsEqualTo(1);
        await Assert.That(chat.Context).IsNull();
        await Assert.That(error.ToString()).Contains("registered");
    }

    private sealed class CapturedChat : IChatService
    {
        public Guid DecisionId { get; } = Guid.NewGuid();

        public ChatContext? Context { get; private set; }

        public string? Text { get; private set; }

        public ChatIntent Intent { get; private set; }

        public Task<AggregateChatSnapshot> ReadAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The CLI must not read aggregate Chat.");
        }

        public Task<AggregateChatSnapshot> SendAggregateAsync(AggregateChatScope scope, string text, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The CLI must not send aggregate Chat.");
        }

        public Task<AggregateChatSnapshot> SendAggregateModeAsync(AggregateChatScope scope, ChatModeId mode, string? text,
            CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The CLI must not send aggregate Chat.");
        }

        public Task<AggregateChatSnapshot> ClearAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The CLI must not clear aggregate Chat.");
        }

        public Task<ChatSnapshot> ReadAsync(ChatContext context, CancellationToken cancellationToken)
        {
            return Task.FromResult(new ChatSnapshot(context, [], [], [], false));
        }

        public Task<IReadOnlyList<ActiveChatSessionSummary>> ListActiveSessionsAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ActiveChatSessionSummary>>([]);
        }

        public Task<ChatSnapshot> SendAsync(ChatContext context, string text, ChatIntent intent, Guid? proposalId, int? expectedRevision,
            CancellationToken cancellationToken)
        {
            Context = context;
            Text = text;
            Intent = intent;
            var decision = new ChatDecision(DecisionId, 1, context, ChatDecisionKind.PublishIssue, ChatDecisionState.Pending,
                "Test issue", "Body");
            return Task.FromResult(new ChatSnapshot(context, [], [decision,], [decision,], false));
        }

        public Task<ChatSnapshot> SendModeAsync(ChatContext context, ChatModeId mode, string? text, Guid? proposalId,
            int? expectedRevision, CancellationToken cancellationToken)
        {
            return SendAsync(context, text ?? "", ChatIntent.Discuss, proposalId, expectedRevision, cancellationToken);
        }

        public Task<ChatSnapshot> ClearAsync(ChatContext context, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The CLI must not clear a conversation.");
        }

        public Task<ChatSnapshot> DecideAsync(ChatContext context, Guid proposalId, int revision, bool approve,
            CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The CLI must not decide.");
        }

        public Task<ChatSnapshot> RetryAsync(ChatContext context, Guid proposalId, int revision, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("The CLI must not retry publication.");
        }
    }
}