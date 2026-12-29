// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryViewModel.Artifacts.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskDeliveryViewModel
{
    [ObservableProperty]
    public partial bool HasArtifacts { get; set; }

    [ObservableProperty]
    public partial bool IsArtifactsCleaned { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PinButtonText))]
    public partial bool IsPinned { get; set; }

    public string PinButtonText
    {
        get
        {
            return IsPinned ? Localization.Tasks.DeliveryUnpin : Localization.Tasks.DeliveryPin;
        }
    }

    [ObservableProperty]
    public partial bool IsReviewed { get; set; }

    [ObservableProperty]
    public partial bool CanMarkReviewed { get; set; }

    [ObservableProperty]
    public partial bool CanCleanArtifacts { get; set; }

    [ObservableProperty]
    public partial bool CanOpenArtifactsFolder { get; set; }

    [ObservableProperty]
    public partial string ArtifactBadgeText { get; set; } = "";

    [ObservableProperty]
    public partial string ArtifactLifecycleText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStagingWarning))]
    public partial string StagingWarning { get; set; } = "";

    public bool HasStagingWarning
    {
        get
        {
            return !string.IsNullOrWhiteSpace(StagingWarning);
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<TaskDeliveryArtifactGroupItem> ArtifactGroups { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCleanedManifest))]
    public partial IReadOnlyList<TaskDeliveryArtifactItem> CleanedManifestEntries { get; set; } = [];

    public bool HasCleanedManifest
    {
        get
        {
            return IsArtifactsCleaned && CleanedManifestEntries.Count > 0;
        }
    }

    [ObservableProperty]
    public partial bool IsActionBusy { get; set; }

    [RelayCommand]
    private Task MarkReviewedAsync()
    {
        return RunArtifactActionAsync((service, root, stateId, project, taskId, token) =>
            service.MarkDeliveryReviewedAsync(root, stateId, project, taskId, token));
    }

    [RelayCommand]
    private Task TogglePinAsync()
    {
        var nextPinned = !IsPinned;
        return RunArtifactActionAsync((service, root, stateId, project, taskId, token) =>
            service.SetDeliveryPinnedAsync(root, stateId, project, taskId, nextPinned, token));
    }

    [RelayCommand]
    private Task CleanArtifactsAsync()
    {
        return RunArtifactActionAsync((service, root, stateId, project, taskId, token) =>
            service.CleanDeliveryArtifactsAsync(root, stateId, project, taskId, token));
    }

    private async Task RunArtifactActionAsync(
        Func<ITaskService, string, Guid, RepositoryIdentity, int, CancellationToken, Task<PreparedTask?>> action)
    {
        if (IsActionBusy || !TryGetActiveTaskContext(out var taskService, out var root, out var registration, out var task))
        {
            return;
        }

        IsActionBusy = true;
        try
        {
            var updated = await action(
                taskService, root, registration.ProjectStateId, registration.Identity, task.Id, CancellationToken.None)
                .ConfigureAwait(true);
            if (updated?.Delivery is not null)
            {
                BindArtifacts(updated.Delivery.Artifacts);
                BindPreviews(updated.Delivery);
            }

            await _refreshTasksAsync().ConfigureAwait(true);
        }
        finally
        {
            IsActionBusy = false;
        }
    }

    [RelayCommand]
    private void OpenArtifactsFolder()
    {
        var storageDir = _getSelectedTask()?.Task.Delivery?.Artifacts?.StorageDirectory;
        if (string.IsNullOrWhiteSpace(storageDir) || !Directory.Exists(storageDir))
        {
            return;
        }

        OpenWithShell(storageDir);
    }

    [RelayCommand]
    private static void OpenArtifactFile(TaskDeliveryArtifactItem? item)
    {
        if (item?.IsAvailable != true || !File.Exists(item.FullPath))
        {
            return;
        }

        OpenWithShell(item.FullPath);
    }

    [RelayCommand]
    private static void RevealArtifactFile(TaskDeliveryArtifactItem? item)
    {
        if (item?.IsAvailable != true || !File.Exists(item.FullPath))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            using var process = Process.Start(new ProcessStartInfo("explorer.exe")
            {
                Arguments = $"/select,\"{item.FullPath}\"",
                UseShellExecute = true,
            });
            return;
        }

        var parent = Path.GetDirectoryName(item.FullPath);
        if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
        {
            return;
        }

        OpenWithShell(parent);
    }

    private void BindArtifacts(TaskDeliveryArtifactSummary? artifacts)
    {
        if (artifacts is null)
        {
            ResetArtifacts();
            return;
        }

        HasArtifacts = true;
        IsArtifactsCleaned = artifacts.IsCleaned;
        IsPinned = artifacts.IsPinned;
        IsReviewed = artifacts.ReviewedAt.HasValue;
        CanMarkReviewed = !artifacts.ReviewedAt.HasValue;
        CanCleanArtifacts = !artifacts.IsCleaned && artifacts.FileCount > 0;
        CanOpenArtifactsFolder = !artifacts.IsCleaned && Directory.Exists(artifacts.StorageDirectory);
        StagingWarning = artifacts.StagingWarning ?? "";

        var sizeText = TaskDeliveryArtifactItem.FormatBytes(artifacts.TotalSizeBytes);
        ArtifactBadgeText = artifacts.IsCleaned
            ? string.Create(CultureInfo.InvariantCulture, $"{artifacts.Entries?.Count ?? artifacts.FileCount} item(s) · cleaned")
            : string.Create(CultureInfo.InvariantCulture, $"{artifacts.FileCount} item(s) · {sizeText}");

        ArtifactLifecycleText = FormatLifecycleText(artifacts);

        var items = (artifacts.Entries ?? [])
            .Select(entry =>
            {
                var fullPath = Path.Combine(artifacts.StorageDirectory, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                var available = !artifacts.IsCleaned && File.Exists(fullPath);
                return new TaskDeliveryArtifactItem(entry, fullPath, available);
            })
            .ToArray();

        if (artifacts.IsCleaned)
        {
            ArtifactGroups = [];
            CleanedManifestEntries = items;
        }
        else
        {
            CleanedManifestEntries = [];
            ArtifactGroups = items
                .GroupBy(item => item.Entry.Category)
                .OrderBy(group => group.Key)
                .Select(group => new TaskDeliveryArtifactGroupItem(
                    group.Key,
                    CategoryTitle(group.Key),
                    group.ToArray()))
                .ToArray();
        }
    }

    private void ResetArtifacts()
    {
        HasArtifacts = false;
        IsArtifactsCleaned = false;
        IsPinned = false;
        IsReviewed = false;
        CanMarkReviewed = false;
        CanCleanArtifacts = false;
        CanOpenArtifactsFolder = false;
        ArtifactBadgeText = "";
        ArtifactLifecycleText = "";
        StagingWarning = "";
        ArtifactGroups = [];
        CleanedManifestEntries = [];
    }

    private string FormatLifecycleText(TaskDeliveryArtifactSummary artifacts)
    {
        if (artifacts.IsCleaned)
        {
            return artifacts.CleanupReason switch
            {
                TaskDeliveryArtifactCleanupReason.Reviewed => Localization.Tasks.DeliveryCleanupReviewed,
                TaskDeliveryArtifactCleanupReason.Expired => Localization.Tasks.DeliveryCleanupExpired,
                TaskDeliveryArtifactCleanupReason.QuotaExceeded => Localization.Tasks.DeliveryCleanupQuota,
                TaskDeliveryArtifactCleanupReason.Replaced => Localization.Tasks.DeliveryCleanupReplaced,
                _ => Localization.Tasks.DeliveryCleanupManual,
            };
        }

        if (artifacts.IsPinned)
        {
            return Localization.Tasks.DeliveryPinnedBadge;
        }

        var reviewPart = artifacts.ReviewedAt.HasValue
            ? Localization.Tasks.DeliveryReviewedBadge
            : Localization.Tasks.DeliveryUnreviewedBadge;
        if (artifacts.ExpiresAt is not { } expiresAt)
        {
            return reviewPart;
        }

        var remaining = expiresAt - _time.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            return $"{reviewPart} · {Localization.Tasks.DeliveryExpiringSoon}";
        }

        var hours = Math.Max(1, (int)Math.Ceiling(remaining.TotalHours));
        var expiresText = Localization.Tasks.DeliveryExpiresInHours.Replace(
            "{0}", hours.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        return $"{reviewPart} · {expiresText}";
    }

    private static string CategoryTitle(TaskDeliveryArtifactCategory category)
    {
        return category switch
        {
            TaskDeliveryArtifactCategory.CompiledOutput => Localization.Tasks.DeliveryCategoryCompiled,
            TaskDeliveryArtifactCategory.VerificationReport => Localization.Tasks.DeliveryCategoryReports,
            TaskDeliveryArtifactCategory.LogsAndMedia => Localization.Tasks.DeliveryCategoryLogsMedia,
            TaskDeliveryArtifactCategory.DiffPatch => Localization.Tasks.DeliveryCategoryDiffPatch,
            _ => Localization.Tasks.DeliveryCategoryOther,
        };
    }
}