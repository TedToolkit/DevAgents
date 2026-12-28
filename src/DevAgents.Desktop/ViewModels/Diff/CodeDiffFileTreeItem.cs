// -----------------------------------------------------------------------
// <copyright file="CodeDiffFileTreeItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class CodeDiffFileTreeItem : ObservableObject
{
    public CodeDiffFileTreeItem(
        string name,
        string fullPath,
        bool isDirectory,
        IReadOnlyList<CodeDiffFileTreeItem>? children = null,
        TaskDeliveryDiffFileItem? file = null,
        string statusBadge = "",
        IBrush? statusBrush = null,
        string insertionsText = "",
        string deletionsText = "",
        int findingCount = 0,
        int openThreadCount = 0,
        bool isViewed = false,
        bool isBinary = false)
    {
        Name = name;
        FullPath = fullPath;
        IsDirectory = isDirectory;
        Children = children ?? [];
        File = file;
        StatusBadge = statusBadge;
        StatusBrush = statusBrush ?? ThemeBrushes.StatusNeutral;
        InsertionsText = insertionsText;
        DeletionsText = deletionsText;
        FindingCount = findingCount;
        OpenThreadCount = openThreadCount;
        IsViewed = isViewed;
        IsBinary = isBinary;
    }

    public string Name { get; }

    public string FullPath { get; }

    public bool IsDirectory { get; }

    public bool IsFile
    {
        get
        {
            return !IsDirectory;
        }
    }

    public IReadOnlyList<CodeDiffFileTreeItem> Children { get; }

    public TaskDeliveryDiffFileItem? File { get; }

    public string StatusBadge { get; }

    public IBrush StatusBrush { get; }

    public string InsertionsText { get; }

    public string DeletionsText { get; }

    public bool IsBinary { get; }

    public bool HasInsertions
    {
        get
        {
            return !string.IsNullOrEmpty(InsertionsText);
        }
    }

    public bool HasDeletions
    {
        get
        {
            return !string.IsNullOrEmpty(DeletionsText);
        }
    }

    public string StatsText
    {
        get
        {
            return IsBinary ? "bin" : $"{InsertionsText} {DeletionsText}".Trim();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFindingCount))]
    public partial int FindingCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenThreadCount))]
    public partial int OpenThreadCount { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameOpacity), nameof(ViewedTooltip))]
    public partial bool IsViewed { get; set; }

    public double NameOpacity
    {
        get
        {
            return IsViewed ? 0.58 : 1.0;
        }
    }

    public string ViewedTooltip
    {
        get
        {
            return IsViewed ? Localization.Tasks.DeliveryViewed : "Mark as viewed";
        }
    }

    public bool HasFindingCount
    {
        get
        {
            return FindingCount > 0;
        }
    }

    public bool HasOpenThreadCount
    {
        get
        {
            return OpenThreadCount > 0;
        }
    }

    public void SyncFromFile()
    {
        if (File is null)
        {
            return;
        }

        IsViewed = File.IsViewed;
        FindingCount = File.FindingCount;
        OpenThreadCount = File.OpenThreadCount;
    }

    [RelayCommand]
    private void ToggleViewed()
    {
        if (File is null)
        {
            return;
        }

        File.IsViewed = !File.IsViewed;
        SyncFromFile();
    }
}