// -----------------------------------------------------------------------
// <copyright file="CodeDiffFileTreeItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class CodeDiffFileTreeItem : ObservableObject
{
    public CodeDiffFileTreeItem(
        string name,
        string fullPath,
        bool isDirectory,
        int depth,
        string statusBadge = "",
        IBrush? statusBrush = null,
        string insertionsText = "",
        string deletionsText = "",
        int findingCount = 0,
        int openThreadCount = 0,
        bool isViewed = false)
    {
        Name = name;
        FullPath = fullPath;
        IsDirectory = isDirectory;
        Depth = depth;
        IndentMargin = new(depth * 14, 0, 0, 0);
        StatusBadge = statusBadge;
        StatusBrush = statusBrush ?? ThemeBrushes.StatusNeutral;
        InsertionsText = insertionsText;
        DeletionsText = deletionsText;
        FindingCount = findingCount;
        OpenThreadCount = openThreadCount;
        IsViewed = isViewed;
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

    public int Depth { get; }

    public Thickness IndentMargin { get; }

    public string StatusBadge { get; }

    public IBrush StatusBrush { get; }

    public string InsertionsText { get; }

    public string DeletionsText { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFindingCount))]
    public partial int FindingCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpenThreadCount))]
    public partial int OpenThreadCount { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; } = true;

    [ObservableProperty]
    public partial bool IsViewed { get; set; }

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
}