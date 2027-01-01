// -----------------------------------------------------------------------
// <copyright file="ChatDecisionMachineTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;

using static DevAgents.Application.Contracts.Dtos.ChatDecisionState;

namespace DevAgents.Tests;

internal sealed class ChatDecisionMachineTests
{
    [Test]
    public async Task HistoryAcceptsOnlyDeclaredDecisionChangesAsync()
    {
        var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new("https://api.github.com/"), 42);
        var context = new ChatContext(Guid.NewGuid(), project);
        var approvedAt = DateTimeOffset.UnixEpoch;
        foreach (var source in Enum.GetValues<ChatDecisionState>())
        {
            var decision = new ChatDecision(Guid.NewGuid(), 1, context, ChatDecisionKind.PublishIssue, source, "Title", "Body");
            var proposal = new ChatProposal(decision, "payload", "context", Guid.NewGuid(),
                ApprovedAt: source is Pending or Rejected or Superseded ? null : approvedAt);
            await Assert.That(decision.CanRetry()).IsEqualTo(source is Approved or Failed or Reconcile);
            await Assert.That(proposal.PreservesHistory(proposal)).IsTrue();

            ChatDecisionState[] allowed = source switch
            {
                Pending => [Approved, Rejected, Superseded,],
                Approved or Failed => [Completed, Failed, Reconcile, Stale,],
                Reconcile => [Completed, Failed, Reconcile,],
                _ => [],
            };
            foreach (var destination in Enum.GetValues<ChatDecisionState>())
            {
                var next = proposal with
                {
                    Decision = decision with { State = destination, Diagnostic = "Updated", },
                    ApprovedAt = destination == Approved ? approvedAt : proposal.ApprovedAt,
                };
                await Assert.That(proposal.PreservesHistory(next)).IsEqualTo(allowed.Contains(destination));
                await Assert.That(proposal.PreservesHistory(next with { PayloadDigest = "changed", })).IsFalse();
                await Assert.That(proposal.PreservesHistory(next with { ApprovedAt = approvedAt.AddDays(1), }))
                    .IsEqualTo(source == Pending && destination == Approved);
            }
        }
    }
}