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
    private static ProjectLaunchPlan? FindApprovedProject(IReadOnlyList<ChatMessage> messages, ProjectDestination destination)
    {
        var previous = messages.Select(item => item.LaunchPlan)
            .LastOrDefault(item => item?.ApprovedAt is not null && item.Account.Id == destination.Account.Id
                && string.Equals(item.FullName, destination.FullName, StringComparison.OrdinalIgnoreCase));
        if (previous is not null && (previous.IsPrivate != destination.IsPrivate
            || ((previous.ApprovedRevision is not null || previous.Published) && previous.Destination != destination)))
        {
            throw new InvalidOperationException("Resume the approved destination before changing its setup.");
        }

        return previous;
    }

    private static void RequireUnusedCheckout(ProjectDestination destination)
    {
        if (!File.Exists(destination.Checkout) && !Directory.Exists(destination.Checkout))
        {
            return;
        }

        throw new InvalidOperationException("That folder is already in use. Choose an unused checkout path.");
    }

    public Task<IReadOnlyList<string>> ListProjectGroupsAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        return workspace.ListProjectGroupsAsync(connectionId, cancellationToken);
    }

    public async Task<ProjectLocations> GetProjectLocationsAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var options = await workspace.ProjectDestinationsAsync(scope, cancellationToken).ConfigureAwait(false);
        return new(options.Roots, options.Accounts);
    }

    public async Task<AggregateChatSnapshot> ReviewProjectDestinationAsync(AggregateChatScope scope, Guid messageId,
        ProjectDestination destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(destination);
        var choices = await workspace.ProjectDestinationsAsync(scope, cancellationToken).ConfigureAwait(false);
        choices.ValidateDestination(destination, scope);
        var claim = await store.ClaimAggregateAsync(scope, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var visible = claim.Data.VisibleMessages;
            if (visible.Count == 0 || visible[^1].Id != messageId || visible[^1].LaunchPlan is not { ApprovedAt: null, } plan)
            {
                throw new InvalidOperationException("Review the latest plan. An approved destination cannot be changed.");
            }

            RequireUnusedCheckout(destination);
            var previous = FindApprovedProject(claim.Data.Messages, destination);
            var revision = Message("Harness", "Review the revised destination.", modeId: ChatModeId.PlanProject);
            var revised = new ProjectLaunchPlan(destination.Account, destination.Root, destination.NamespacePath,
                destination.Name, destination.IsPrivate, plan.Brief, plan.Files, previous?.OperationId ?? revision.Id,
                RepositoryId: previous?.RepositoryId,
                DefaultBranch: destination.DefaultBranch, RelativePath: destination.RelativePath);
            var preview = ProjectDestinations.Preview(revised);
            await workspace.CheckAggregateChatTextAsync(preview, cancellationToken).ConfigureAwait(false);
            await AppendAggregateAsync(claim, revision with { Text = preview, LaunchPlan = revised, }, cancellationToken)
                .ConfigureAwait(false);
        }

        return await ReadAggregateAsync(scope, cancellationToken).ConfigureAwait(false);
    }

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
        var summary = $"Created {plan.FullName} at {plan.Checkout} on {plan.DefaultBranch}.\n\n{plan.Brief}\n\n"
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