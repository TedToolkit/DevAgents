// -----------------------------------------------------------------------
// <copyright file="TaskPreparationService.Feedback.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public sealed partial class TaskPreparationService
{
    public async Task EditDeliveryFeedbackAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        Guid requestId, DeliveryFeedbackNote original, string? replacement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(original);
        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        if (replacement is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(replacement);
            await workspace.CheckChatTextAsync(new ChatContext(projectStateId, project, TaskId: id), replacement, cancellationToken)
                .ConfigureAwait(false);
        }

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var task = claim.Data.Tasks.Single(item => item.Id == id);
        if (task.IsArchived || task.LastControlAction != TaskControlAction.Start || task.DeliveryApprovalRequired != true
            || task.Delivery is not { DeliveryPhase: TaskDeliveryPhases.AWAITING_APPROVAL, } delivery
            || delivery.ApprovalRequestId != requestId || delivery.ApprovalDefinitionRevision != task.Current.Revision)
        {
            throw new InvalidOperationException("This decision has expired. Refresh Delivery to see the current candidate.");
        }

        var updated = EditNote(delivery, original, replacement);
        await TaskWorkflowStateStore.CommitTaskAsync(claim, task with { Delivery = updated, }, cancellationToken)
            .ConfigureAwait(false);
    }

    internal static TaskDeliveryRecord EditNote(TaskDeliveryRecord delivery, DeliveryFeedbackNote original, string? replacement)
    {
        var notes = delivery.QueuedNotes.ToList();
        var index = notes.IndexOf(original);
        var images = delivery.FeedbackImages?.ToList() ?? [];
        if (index < 0 || notes.Sum(note => note.ImageCount) != images.Count)
        {
            throw new InvalidOperationException("The feedback has changed. Refresh Delivery before editing it.");
        }

        if (replacement is not null)
        {
            notes[index] = original with { Text = replacement.Trim(), };
        }
        else
        {
            notes.RemoveAt(index);
            if (original.ImageCount > 0)
            {
                var offset = notes.Take(index).Sum(note => note.ImageCount);
                images.RemoveRange(offset, original.ImageCount);
                for (var i = index; i < notes.Count; i++)
                {
                    var note = notes[i];
                    var text = note.Text;
                    for (var image = 1; image <= note.ImageCount; image++)
                    {
                        var oldLabel = string.Create(CultureInfo.InvariantCulture, $"\nImage {offset + original.ImageCount + image} (");
                        var newLabel = string.Create(CultureInfo.InvariantCulture, $"\nImage {offset + image} (");
                        text = text.Replace(oldLabel, newLabel, StringComparison.Ordinal);
                    }

                    notes[i] = note with { Text = text, };
                    offset += note.ImageCount;
                }
            }
        }

        // Preserve the original Chat journal and retry IDs. Only the outgoing batch changes.
        return delivery with
        {
            PendingFeedback = notes.Count == 0 ? null : string.Join("\n\n", notes.Select(note => note.Text)),
            FeedbackNotes = notes,
            FeedbackImages = images.Count == 0 ? null : images,
        };
    }
}