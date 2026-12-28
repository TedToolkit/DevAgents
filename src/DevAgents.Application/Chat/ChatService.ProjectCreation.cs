// -----------------------------------------------------------------------
// <copyright file="ChatService.ProjectCreation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;

namespace DevAgents.Application.Chat;

internal sealed partial class ChatService
{
    public async Task<ProjectLaunchResult> ConfirmProjectAsync(AggregateChatScope scope, Guid messageId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var claim = await store.ClaimAggregateAsync(scope, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var visible = claim.Data.VisibleMessages;
        var latest = visible.Count > 0 ? visible[^1] : null;
        if (latest is not { ModeId: ChatModeId.PlanProject, LaunchPlan: { } plan, } || latest.Id != messageId)
        {
            throw new InvalidOperationException("The plan changed. Review the latest response before creating a project.");
        }

        var destinations = await workspace.ProjectDestinationsAsync(scope, cancellationToken).ConfigureAwait(false);
        destinations.Validate(plan, scope);
        await workspace.CheckAggregateChatTextAsync(ProjectDestinations.Preview(plan), cancellationToken).ConfigureAwait(false);
        var approved = plan with { ApprovedAt = plan.ApprovedAt ?? time.GetUtcNow(), };
        await SaveProgressAsync(approved).ConfigureAwait(false);
        var identity = await workspace.ProvisionAsync(approved, SaveProgressAsync, cancellationToken).ConfigureAwait(false);
        var registration = workspace.State.Manifest?.Projects.SingleOrDefault(item => item.Identity == identity)
            ?? throw new InvalidOperationException("Reopen the project workspace to finish the handoff.");
        var context = new ChatContext(registration.ProjectStateId, identity);
        var summary = $"Created {plan.FullName} at {plan.Checkout} on main.\n\n{plan.Brief}\n\n"
            + $"Published {plan.Files.Count} files. build/verify.ps1 and remote revision checks passed. "
            + "Git integrity, whitespace and JSON checks passed. See README.md for application tests.\n\n"
            + $"Account: {plan.Account.Provider} · {plan.Account.LastKnownLogin} · {(plan.IsPrivate ? "Private" : "Public")}\n"
            + "Starter files: " + string.Join(", ", plan.Files.Keys);
        var project = await ClaimProjectAsync(identity, cancellationToken).ConfigureAwait(false);
        await using (project.ConfigureAwait(false))
        {
            if (!project.Data.Messages.Any(item => item.Message.Id == messageId))
            {
                var handoff = Message("Harness", summary, modeId: ChatModeId.Ask) with { Id = messageId, };
                await AppendAsync(project, context, handoff, cancellationToken).ConfigureAwait(false);
            }
        }

        InvalidateActiveSessionCache(identity);
        var completed = Message("Harness", summary, modeId: ChatModeId.PlanProject);
        await claim.WriteAsync(claim.Data with
        {
            Messages = [.. claim.Data.Messages.Select(item => item.LaunchPlan?.OperationId == plan.OperationId
                ? item with { LaunchPlan = null, } : item), completed,],
        }, CancellationToken.None).ConfigureAwait(false);
        return new(WorkspacePaths.NormalizeScopePath(plan.Root), identity);

        Task SaveProgressAsync(ProjectLaunchPlan progress)
        {
            var updated = latest with { LaunchPlan = progress, };
            return claim.WriteAsync(claim.Data with { Messages = [.. claim.Data.Messages.SkipLast(1), updated,], },
                CancellationToken.None);
        }
    }
}