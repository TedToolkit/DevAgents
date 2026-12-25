// -----------------------------------------------------------------------
// <copyright file="AgentActivityPublisher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Workspaces;

namespace DevAgents.Application.Activity;

internal static class AgentActivityPublisher
{
    public static AgentActivityTarget CreateTarget(
        WorkspaceState state,
        RepositoryIdentity project,
        in Guid projectStateId = default,
        ProjectObjectKind? objectKind = null,
        int? objectId = null,
        int? previewTaskId = null,
        Guid? preparationId = null,
        Guid? proposalId = null,
        int? proposalRevision = null,
        bool openChat = false)
    {
        var observation = state.Projects.FirstOrDefault(item => item.Registration.Identity == project);
        var stateId = projectStateId != Guid.Empty
            ? projectStateId
            : observation?.Registration.ProjectStateId ?? Guid.Empty;
        var name = observation?.Registration.LastKnownFullName;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = $"{project.Provider} #{project.RepositoryId}";
        }

        return new(
            state.Root ?? "",
            stateId,
            project,
            name,
            objectKind,
            objectId,
            previewTaskId,
            preparationId,
            proposalId,
            proposalRevision,
            openChat);
    }

    public static async Task TryPublishAsync(
        IAgentActivityService? activity,
        AgentActivityRole role,
        AgentActivityEventKind eventKind,
        AgentActivityAttention attention,
        AgentActivityTarget target,
        TimeProvider time,
        string? replacementKey = null,
        string? subjectTitle = null,
        int? count = null,
        string? detail = null,
        bool isSample = false,
        CancellationToken cancellationToken = default)
    {
        if (activity is null)
        {
            return;
        }

        try
        {
            var message = new AgentActivityMessage(
                Guid.NewGuid(),
                time.GetUtcNow(),
                role,
                eventKind,
                attention,
                target,
                replacementKey,
                subjectTitle,
                count,
                detail,
                IsRead: false,
                IsSample: isSample);
            await activity.PublishAsync(message, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (InvalidOperationException)
        {
        }
        catch (IOException)
        {
        }
    }

    public static async Task TryResolveAsync(
        IAgentActivityService? activity,
        string replacementKey,
        AgentActivityAttention resolution,
        CancellationToken cancellationToken = default)
    {
        if (activity is null || string.IsNullOrWhiteSpace(replacementKey))
        {
            return;
        }

        try
        {
            await activity.ResolveByKeyAsync(replacementKey, resolution, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (InvalidOperationException)
        {
        }
        catch (IOException)
        {
        }
    }
}