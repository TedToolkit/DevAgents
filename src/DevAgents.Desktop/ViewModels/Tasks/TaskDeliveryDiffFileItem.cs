// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryDiffFileItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskDeliveryDiffFileItem : ObservableObject
{
    private readonly Action<TaskDeliveryDiffFileItem>? _onExpandRequested;

    private readonly Action<TaskDeliveryDiffFileItem>? _onViewedChanged;

    public TaskDeliveryDiffFileItem(
        TaskDeliveryDiffFileEntry entry,
        Uri? remoteFileUrl = null,
        string? localFilePath = null,
        Action<TaskDeliveryDiffFileItem>? onExpandRequested = null,
        Action<TaskDeliveryDiffFileItem>? onViewedChanged = null,
        bool? canOpenLocalFile = null)
    {
        Entry = entry;
        RemoteFileUrl = remoteFileUrl;
        LocalFilePath = localFilePath;
        CanOpenLocalFile = canOpenLocalFile ?? (!string.IsNullOrWhiteSpace(localFilePath) && File.Exists(localFilePath));
        _onExpandRequested = onExpandRequested;
        _onViewedChanged = onViewedChanged;
        DiffStatBlocks = BuildDiffStatBlocks(entry);
    }

    public TaskDeliveryDiffFileEntry Entry { get; }

    public Uri? RemoteFileUrl { get; }

    public string? LocalFilePath { get; }

    public string Path
    {
        get
        {
            return Entry.Path;
        }
    }

    public string DisplayPath
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Entry.PreviousPath)
                && !string.Equals(Entry.PreviousPath, Entry.Path, StringComparison.Ordinal)
                ? $"{Entry.PreviousPath} → {Entry.Path}"
                : Entry.Path;
        }
    }

    public string StatusBadge
    {
        get
        {
            return Entry.Status switch
            {
                TaskDeliveryDiffFileStatus.Added => "A",
                TaskDeliveryDiffFileStatus.Deleted => "D",
                TaskDeliveryDiffFileStatus.Renamed => "R",
                TaskDeliveryDiffFileStatus.Copied => "C",
                TaskDeliveryDiffFileStatus.Binary => "B",
                _ => "M",
            };
        }
    }

    public string StatusLabel
    {
        get
        {
            return Entry.Status switch
            {
                TaskDeliveryDiffFileStatus.Added => "Added",
                TaskDeliveryDiffFileStatus.Deleted => "Deleted",
                TaskDeliveryDiffFileStatus.Renamed => "Renamed",
                TaskDeliveryDiffFileStatus.Copied => "Copied",
                TaskDeliveryDiffFileStatus.Binary => "Binary",
                _ => "Modified",
            };
        }
    }

    public IBrush StatusBrush
    {
        get
        {
            return Entry.Status switch
            {
                TaskDeliveryDiffFileStatus.Added => ThemeBrushes.StatusSuccess,
                TaskDeliveryDiffFileStatus.Deleted => ThemeBrushes.StatusDanger,
                TaskDeliveryDiffFileStatus.Renamed or TaskDeliveryDiffFileStatus.Copied => ThemeBrushes.IconCategoryGit,
                _ => ThemeBrushes.IconCategoryCode,
            };
        }
    }

    public string InsertionsText
    {
        get
        {
            return Entry.Insertions > 0
                ? string.Create(CultureInfo.InvariantCulture, $"+{Entry.Insertions}")
                : "";
        }
    }

    public string DeletionsText
    {
        get
        {
            return Entry.Deletions > 0
                ? string.Create(CultureInfo.InvariantCulture, $"-{Entry.Deletions}")
                : "";
        }
    }

    public bool HasInsertions
    {
        get
        {
            return Entry.Insertions > 0;
        }
    }

    public bool HasDeletions
    {
        get
        {
            return Entry.Deletions > 0;
        }
    }

    public string StatsText
    {
        get
        {
            return Entry.IsBinary ? "binary" : $"+{Entry.Insertions} -{Entry.Deletions}";
        }
    }

    public IReadOnlyList<IBrush> DiffStatBlocks { get; }

    public IBrush DiffStatBlock0
    {
        get
        {
            return DiffStatBlocks[0];
        }
    }

    public IBrush DiffStatBlock1
    {
        get
        {
            return DiffStatBlocks[1];
        }
    }

    public IBrush DiffStatBlock2
    {
        get
        {
            return DiffStatBlocks[2];
        }
    }

    public IBrush DiffStatBlock3
    {
        get
        {
            return DiffStatBlocks[3];
        }
    }

    public IBrush DiffStatBlock4
    {
        get
        {
            return DiffStatBlocks[4];
        }
    }

    public bool HasRemoteFileUrl
    {
        get
        {
            return RemoteFileUrl is not null;
        }
    }

    public bool CanOpenLocalFile { get; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsViewed { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsLoaded { get; set; }

    [ObservableProperty]
    public partial bool IsBinary { get; set; }

    [ObservableProperty]
    public partial bool IsTruncated { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; set; } = "";

    public bool HasNotice
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Notice);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLines))]
    public partial IReadOnlyList<TaskDeliveryDiffLineItem> Lines { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFindingBadge))]
    public partial int FindingCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenThreadBadge))]
    public partial int OpenThreadCount { get; set; }

    [ObservableProperty]
    public partial bool IsHighlighted { get; set; }

    public bool HasFindingBadge
    {
        get
        {
            return FindingCount > 0;
        }
    }

    public bool HasOpenThreadBadge
    {
        get
        {
            return OpenThreadCount > 0;
        }
    }

    public bool HasLines
    {
        get
        {
            return Lines.Count > 0;
        }
    }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value && !IsLoaded && !IsLoading)
        {
            _onExpandRequested?.Invoke(this);
        }
    }

    partial void OnIsViewedChanged(bool value)
    {
        IsExpanded = !value;
        _onViewedChanged?.Invoke(this);
    }

    [RelayCommand]
    private void ToggleExpanded()
    {
        IsExpanded = !IsExpanded;
    }

    internal static IBrush[] BuildDiffStatBlocks(TaskDeliveryDiffFileEntry entry)
    {
        const int totalBlocks = 5;
        var blocks = new IBrush[totalBlocks];
        if (entry.IsBinary || (entry.Insertions == 0 && entry.Deletions == 0))
        {
            for (var i = 0; i < totalBlocks; i++)
            {
                blocks[i] = ThemeBrushes.UsageTrack;
            }

            return blocks;
        }

        var total = entry.Insertions + entry.Deletions;
        var addedBlocks = entry.Insertions > 0
            ? Math.Max(1, (int)Math.Round(totalBlocks * (entry.Insertions / (double)total), MidpointRounding.AwayFromZero))
            : 0;
        var deletedBlocks = entry.Deletions > 0
            ? Math.Max(1, (int)Math.Round(totalBlocks * (entry.Deletions / (double)total), MidpointRounding.AwayFromZero))
            : 0;

        while (addedBlocks + deletedBlocks > totalBlocks)
        {
            if (addedBlocks >= deletedBlocks && addedBlocks > 1)
            {
                addedBlocks--;
            }
            else if (deletedBlocks > 1)
            {
                deletedBlocks--;
            }
            else
            {
                break;
            }
        }

        for (var i = 0; i < totalBlocks; i++)
        {
            if (i < addedBlocks)
            {
                blocks[i] = ThemeBrushes.StatusSuccess;
            }
            else if (i < addedBlocks + deletedBlocks)
            {
                blocks[i] = ThemeBrushes.StatusDanger;
            }
            else
            {
                blocks[i] = ThemeBrushes.UsageTrack;
            }
        }

        return blocks;
    }
}