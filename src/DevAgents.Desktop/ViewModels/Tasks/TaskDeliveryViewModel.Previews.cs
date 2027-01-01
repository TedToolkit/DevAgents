// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryViewModel.Previews.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media.Imaging;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskDeliveryViewModel
{
    private Guid? _previewBundle;

    internal Func<AgentActivityTarget, Guid, Guid, Task<bool>>? OpenPreviewFeedback { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<DeliveryPreviewItem> Previews { get; set; } = [];

    [ObservableProperty]
    public partial string PreviewMessage { get; set; } = "";

    [ObservableProperty]
    public partial string LocalWorktree { get; set; } = "";

    private void BindPreviews(TaskDeliveryRecord? delivery)
    {
        LocalWorktree = delivery is not null && Directory.Exists(delivery.WorktreePath) ? delivery.WorktreePath : "";
        var bundle = delivery?.Artifacts is { IsCleaned: false, } artifacts ? artifacts.BundleId : null;
        if (bundle is not null && bundle == _previewBundle)
        {
            return;
        }

        _previewBundle = bundle;
        foreach (var item in Previews)
        {
            item.Picture?.Dispose();
        }

        Previews = [];
        PreviewMessage = delivery?.DeliveryPhase == TaskDeliveryPhases.AWAITING_APPROVAL
            ? Localization.ProjectSettings.NoBuild
            : "";
        if (bundle is not { } id)
        {
            return;
        }

        _ = LoadPreviewsAsync(id);
    }

    private async Task LoadPreviewsAsync(Guid bundle)
    {
        if (!TryGetActiveTaskContext(out var service, out var root, out var registration, out var task))
        {
            return;
        }

        try
        {
            var results = await Task.Run(() => service.ReadDeliveryPreviewsAsync(
                root, registration.ProjectStateId, registration.Identity, task.Id, bundle, CancellationToken.None)).ConfigureAwait(true);
            if (_previewBundle != bundle)
            {
                return;
            }

            var items = new List<DeliveryPreviewItem>();
            foreach (var preview in results)
            {
                Bitmap? picture = null;
                if (!preview.Image.IsEmpty)
                {
                    var stream = new MemoryStream(preview.Image.ToArray());
                    await using var lifetime = stream.ConfigureAwait(true);
                    picture = Bitmap.DecodeToWidth(stream, 1200);
                }

                items.Add(new(bundle, preview.RelativePath, preview.CanRun, picture, preview.Example, preview.Image, preview.Caption));
            }

            Previews = items;
            if (items.Any(item => item.CanRun))
            {
                PreviewMessage = "";
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (_previewBundle == bundle)
            {
                PreviewMessage = ex.Message;
            }
        }
    }

    [RelayCommand]
    private async Task RunBuildAsync(DeliveryPreviewItem? item)
    {
        if (item is not { CanRun: true, } || item.Bundle != _previewBundle
            || !TryGetActiveTaskContext(out var service, out var root, out var registration, out var task))
        {
            return;
        }

        try
        {
            var target = new AgentActivityTarget(root, registration.ProjectStateId, registration.Identity, "",
                ProjectObjectKind.Task, task.Id);
            var bundle = item.Bundle;
            Func<Task<bool>>? open = task.Delivery?.ApprovalRequestId is { } request && OpenPreviewFeedback is { } navigate
                ? () => navigate(target, bundle, request)
                : null;
            await Task.Run(() => service.RunDeliveryBuildAsync(root, registration.ProjectStateId, registration.Identity,
                task.Id, bundle, item.Path, open, CancellationToken.None)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (item.Bundle == _previewBundle)
            {
                PreviewMessage = ex.Message;
            }
        }
    }

    [RelayCommand]
    private void OpenWorktree()
    {
        if (!Directory.Exists(LocalWorktree))
        {
            return;
        }

        OpenWithShell(LocalWorktree);
    }
}