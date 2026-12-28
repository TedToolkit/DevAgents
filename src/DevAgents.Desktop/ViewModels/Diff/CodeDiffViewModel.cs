// -----------------------------------------------------------------------
// <copyright file="CodeDiffViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal abstract partial class CodeDiffViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffFiles), nameof(HasMultipleDiffFiles), nameof(ViewedProgressText))]
    public partial IReadOnlyList<TaskDeliveryDiffFileItem> DiffFiles { get; set; } = [];

    public ObservableCollection<TaskDeliveryDiffFileItem> FilteredDiffFiles { get; } = [];

    public ObservableCollection<CodeDiffFileTreeItem> FileTreeItems { get; } = [];

    public bool HasDiffFiles
    {
        get
        {
            return DiffFiles.Count > 0;
        }
    }

    public bool HasMultipleDiffFiles
    {
        get
        {
            return DiffFiles.Count > 1;
        }
    }

    public string ViewedProgressText
    {
        get
        {
            return CodeDiffNavigationHelper.FormatViewedProgress(DiffFiles);
        }
    }

    [ObservableProperty]
    public partial bool IsFileTreeExpanded { get; set; } = true;

    [ObservableProperty]
    public partial string DiffFilterText { get; set; } = "";

    partial void OnDiffFilterTextChanged(string value)
    {
        ApplyDiffFilter();
    }

    [ObservableProperty]
    public partial string TotalInsertionsText { get; set; } = "";

    [ObservableProperty]
    public partial string TotalDeletionsText { get; set; } = "";

    [ObservableProperty]
    public partial string DiffSummaryFilesText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsLoadingDiff { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiffUnavailableReason))]
    public partial string DiffUnavailableReason { get; set; } = "";

    public bool HasDiffUnavailableReason
    {
        get
        {
            return !string.IsNullOrWhiteSpace(DiffUnavailableReason);
        }
    }

    [ObservableProperty]
    public partial TaskDeliveryDiffFileItem? SelectedDiffFile { get; set; }

    [ObservableProperty]
    public partial string? SelectedTreeFilePath { get; set; }

    [RelayCommand]
    private static void OpenLocalDiffFile(TaskDeliveryDiffFileItem? item)
    {
        CodeDiffNavigationHelper.OpenLocalFile(item);
    }

    [RelayCommand]
    private void ToggleFileTree()
    {
        IsFileTreeExpanded = !IsFileTreeExpanded;
    }

    [RelayCommand]
    private void SelectTreeFile(CodeDiffFileTreeItem? treeItem)
    {
        if (treeItem?.IsDirectory != false)
        {
            return;
        }

        FocusFileInDiff(treeItem.FullPath);
    }

    [RelayCommand]
    private void SelectPreviousDiffFile()
    {
        StepSelectedDiffFile(-1);
    }

    [RelayCommand]
    private void SelectNextDiffFile()
    {
        StepSelectedDiffFile(1);
    }

    protected void SetDiffSummary(IReadOnlyList<TaskDeliveryDiffFileItem> files, int insertions, int deletions)
    {
        DiffFiles = files;
        TotalInsertionsText = CodeDiffNavigationHelper.FormatSignedCount('+', insertions);
        TotalDeletionsText = CodeDiffNavigationHelper.FormatSignedCount('-', deletions);
        DiffSummaryFilesText = CodeDiffNavigationHelper.FormatSummaryFiles(files.Count);
    }

    protected void FileViewedChanged(TaskDeliveryDiffFileItem file)
    {
        OnPropertyChanged(nameof(ViewedProgressText));
        CodeDiffFileTreeBuilder.SyncFileNode(FileTreeItems, file);
    }

    protected abstract void ApplyDiffFilter();

    protected void UpdateDiffNavigation(IReadOnlyList<TaskDeliveryDiffFileItem> matching)
    {
        CodeDiffNavigationHelper.RebuildTree(FileTreeItems, matching);
        SelectFile(CodeDiffNavigationHelper.ResolveSelection(matching, SelectedDiffFile));
    }

    protected virtual void SelectFile(TaskDeliveryDiffFileItem? target)
    {
        SelectedDiffFile = target;
        SelectedTreeFilePath = target?.Path;
    }

    protected void FocusFileInDiff(string filePath)
    {
        SelectedTreeFilePath = filePath;
        if (!string.IsNullOrWhiteSpace(DiffFilterText)
            && !filePath.Contains(DiffFilterText.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            DiffFilterText = "";
        }

        var target = CodeDiffNavigationHelper.FindFileByPath(DiffFiles, filePath);
        if (target is null)
        {
            return;
        }

        SelectFile(target);
    }

    private void StepSelectedDiffFile(int delta)
    {
        var target = CodeDiffNavigationHelper.StepSelection(FilteredDiffFiles, SelectedDiffFile, delta);
        if (target is null)
        {
            return;
        }

        SelectFile(target);
    }

    protected void ResetDiff()
    {
        DiffFiles = [];
        FilteredDiffFiles.Clear();
        FileTreeItems.Clear();
        DiffFilterText = "";
        TotalInsertionsText = "";
        TotalDeletionsText = "";
        DiffSummaryFilesText = "";
        IsLoadingDiff = false;
        DiffUnavailableReason = "";
        SelectedTreeFilePath = null;
        SelectedDiffFile = null;
    }
}