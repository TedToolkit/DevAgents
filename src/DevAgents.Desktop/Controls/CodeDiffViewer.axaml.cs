// -----------------------------------------------------------------------
// <copyright file="CodeDiffViewer.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections;
using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;

using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Desktop.Controls;

internal sealed partial class CodeDiffViewer : UserControl
{
    public static readonly StyledProperty<IEnumerable?> FilesProperty =
        AvaloniaProperty.Register<CodeDiffViewer, IEnumerable?>(nameof(Files));

    public static readonly StyledProperty<IEnumerable?> FileTreeItemsProperty =
        AvaloniaProperty.Register<CodeDiffViewer, IEnumerable?>(nameof(FileTreeItems));

    public static readonly StyledProperty<bool> ShowFileTreeProperty =
        AvaloniaProperty.Register<CodeDiffViewer, bool>(nameof(ShowFileTree));

    public static readonly StyledProperty<bool> IsFileTreeExpandedProperty =
        AvaloniaProperty.Register<CodeDiffViewer, bool>(nameof(IsFileTreeExpanded), defaultValue: true);

    public static readonly DirectProperty<CodeDiffViewer, bool> IsTreePanelVisibleProperty =
        AvaloniaProperty.RegisterDirect<CodeDiffViewer, bool>(
            nameof(IsTreePanelVisible),
            o => o.IsTreePanelVisible);

    public static readonly StyledProperty<string> FilterTextProperty =
        AvaloniaProperty.Register<CodeDiffViewer, string>(
            nameof(FilterText),
            defaultValue: "",
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> TotalInsertionsTextProperty =
        AvaloniaProperty.Register<CodeDiffViewer, string>(nameof(TotalInsertionsText), defaultValue: "");

    public static readonly StyledProperty<string> TotalDeletionsTextProperty =
        AvaloniaProperty.Register<CodeDiffViewer, string>(nameof(TotalDeletionsText), defaultValue: "");

    public static readonly StyledProperty<string> SummaryFilesTextProperty =
        AvaloniaProperty.Register<CodeDiffViewer, string>(nameof(SummaryFilesText), defaultValue: "");

    public static readonly StyledProperty<bool> IsLoadingProperty =
        AvaloniaProperty.Register<CodeDiffViewer, bool>(nameof(IsLoading));

    public static readonly StyledProperty<string> UnavailableReasonProperty =
        AvaloniaProperty.Register<CodeDiffViewer, string>(nameof(UnavailableReason), defaultValue: "");

    public static readonly StyledProperty<bool> HasUnavailableReasonProperty =
        AvaloniaProperty.Register<CodeDiffViewer, bool>(nameof(HasUnavailableReason));

    public static readonly StyledProperty<ICommand?> ExpandAllCommandProperty =
        AvaloniaProperty.Register<CodeDiffViewer, ICommand?>(nameof(ExpandAllCommand));

    public static readonly StyledProperty<ICommand?> CollapseAllCommandProperty =
        AvaloniaProperty.Register<CodeDiffViewer, ICommand?>(nameof(CollapseAllCommand));

    public static readonly StyledProperty<ICommand?> ToggleFileTreeCommandProperty =
        AvaloniaProperty.Register<CodeDiffViewer, ICommand?>(nameof(ToggleFileTreeCommand));

    public static readonly StyledProperty<ICommand?> SelectTreeFileCommandProperty =
        AvaloniaProperty.Register<CodeDiffViewer, ICommand?>(nameof(SelectTreeFileCommand));

    public static readonly StyledProperty<ICommand?> LoadFullFileDiffCommandProperty =
        AvaloniaProperty.Register<CodeDiffViewer, ICommand?>(nameof(LoadFullFileDiffCommand));

    public static readonly StyledProperty<TaskDeliveryDiffFileItem?> ScrollTargetFileProperty =
        AvaloniaProperty.Register<CodeDiffViewer, TaskDeliveryDiffFileItem?>(nameof(ScrollTargetFile));

    public CodeDiffViewer()
    {
        InitializeComponent();
    }

    public IEnumerable? Files
    {
        get
        {
            return GetValue(FilesProperty);
        }

        set
        {
            SetValue(FilesProperty, value);
        }
    }

    public IEnumerable? FileTreeItems
    {
        get
        {
            return GetValue(FileTreeItemsProperty);
        }

        set
        {
            SetValue(FileTreeItemsProperty, value);
        }
    }

    public bool ShowFileTree
    {
        get
        {
            return GetValue(ShowFileTreeProperty);
        }

        set
        {
            SetValue(ShowFileTreeProperty, value);
        }
    }

    public bool IsFileTreeExpanded
    {
        get
        {
            return GetValue(IsFileTreeExpandedProperty);
        }

        set
        {
            SetValue(IsFileTreeExpandedProperty, value);
        }
    }

    public bool IsTreePanelVisible
    {
        get
        {
            return ShowFileTree && IsFileTreeExpanded;
        }
    }

    public string FilterText
    {
        get
        {
            return GetValue(FilterTextProperty);
        }

        set
        {
            SetValue(FilterTextProperty, value);
        }
    }

    public string TotalInsertionsText
    {
        get
        {
            return GetValue(TotalInsertionsTextProperty);
        }

        set
        {
            SetValue(TotalInsertionsTextProperty, value);
        }
    }

    public string TotalDeletionsText
    {
        get
        {
            return GetValue(TotalDeletionsTextProperty);
        }

        set
        {
            SetValue(TotalDeletionsTextProperty, value);
        }
    }

    public string SummaryFilesText
    {
        get
        {
            return GetValue(SummaryFilesTextProperty);
        }

        set
        {
            SetValue(SummaryFilesTextProperty, value);
        }
    }

    public bool IsLoading
    {
        get
        {
            return GetValue(IsLoadingProperty);
        }

        set
        {
            SetValue(IsLoadingProperty, value);
        }
    }

    public string UnavailableReason
    {
        get
        {
            return GetValue(UnavailableReasonProperty);
        }

        set
        {
            SetValue(UnavailableReasonProperty, value);
        }
    }

    public bool HasUnavailableReason
    {
        get
        {
            return GetValue(HasUnavailableReasonProperty);
        }

        set
        {
            SetValue(HasUnavailableReasonProperty, value);
        }
    }

    public ICommand? ExpandAllCommand
    {
        get
        {
            return GetValue(ExpandAllCommandProperty);
        }

        set
        {
            SetValue(ExpandAllCommandProperty, value);
        }
    }

    public ICommand? CollapseAllCommand
    {
        get
        {
            return GetValue(CollapseAllCommandProperty);
        }

        set
        {
            SetValue(CollapseAllCommandProperty, value);
        }
    }

    public ICommand? ToggleFileTreeCommand
    {
        get
        {
            return GetValue(ToggleFileTreeCommandProperty);
        }

        set
        {
            SetValue(ToggleFileTreeCommandProperty, value);
        }
    }

    public ICommand? SelectTreeFileCommand
    {
        get
        {
            return GetValue(SelectTreeFileCommandProperty);
        }

        set
        {
            SetValue(SelectTreeFileCommandProperty, value);
        }
    }

    public ICommand? LoadFullFileDiffCommand
    {
        get
        {
            return GetValue(LoadFullFileDiffCommandProperty);
        }

        set
        {
            SetValue(LoadFullFileDiffCommandProperty, value);
        }
    }

    public TaskDeliveryDiffFileItem? ScrollTargetFile
    {
        get
        {
            return GetValue(ScrollTargetFileProperty);
        }

        set
        {
            SetValue(ScrollTargetFileProperty, value);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowFileTreeProperty || change.Property == IsFileTreeExpandedProperty)
        {
            RaisePropertyChanged(IsTreePanelVisibleProperty, !IsTreePanelVisible, IsTreePanelVisible);
        }
        else if (change.Property == ScrollTargetFileProperty && change.NewValue is TaskDeliveryDiffFileItem target)
        {
            DiffFileList.ScrollIntoView(target);
        }
    }

    private void OnNonSelectableListSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (sender is not ListBox { SelectedIndex: >= 0, } list)
        {
            return;
        }

        list.SelectedIndex = -1;
    }

    private async void OnOpenRemoteFileClick(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: Uri url, } || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        if (url.Scheme is not ("https" or "http"))
        {
            return;
        }

        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }
}