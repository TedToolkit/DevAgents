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

    public static readonly StyledProperty<bool> HasFilesProperty =
        AvaloniaProperty.Register<CodeDiffViewer, bool>(nameof(HasFiles));

    public static readonly StyledProperty<bool> HasMultipleFilesProperty =
        AvaloniaProperty.Register<CodeDiffViewer, bool>(nameof(HasMultipleFiles));

    public static readonly StyledProperty<string> ViewedProgressTextProperty =
        AvaloniaProperty.Register<CodeDiffViewer, string>(nameof(ViewedProgressText), defaultValue: "");

    public static readonly DirectProperty<CodeDiffViewer, bool> HasViewedProgressProperty =
        AvaloniaProperty.RegisterDirect<CodeDiffViewer, bool>(
            nameof(HasViewedProgress),
            o => o.HasViewedProgress);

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

    public static readonly StyledProperty<Uri?> FallbackLinkUrlProperty =
        AvaloniaProperty.Register<CodeDiffViewer, Uri?>(nameof(FallbackLinkUrl));

    public static readonly StyledProperty<string> FallbackLinkLabelProperty =
        AvaloniaProperty.Register<CodeDiffViewer, string>(nameof(FallbackLinkLabel), defaultValue: "");

    public static readonly StyledProperty<ICommand?> FallbackLinkCommandProperty =
        AvaloniaProperty.Register<CodeDiffViewer, ICommand?>(nameof(FallbackLinkCommand));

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

    public static readonly StyledProperty<ICommand?> OpenLocalFileCommandProperty =
        AvaloniaProperty.Register<CodeDiffViewer, ICommand?>(nameof(OpenLocalFileCommand));

    public static readonly StyledProperty<ICommand?> OpenRemoteFileCommandProperty =
        AvaloniaProperty.Register<CodeDiffViewer, ICommand?>(nameof(OpenRemoteFileCommand));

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
            return ShowFileTree && IsFileTreeExpanded && HasFiles;
        }
    }

    public bool HasFiles
    {
        get
        {
            return GetValue(HasFilesProperty);
        }

        set
        {
            SetValue(HasFilesProperty, value);
        }
    }

    public bool HasMultipleFiles
    {
        get
        {
            return GetValue(HasMultipleFilesProperty);
        }

        set
        {
            SetValue(HasMultipleFilesProperty, value);
        }
    }

    public string ViewedProgressText
    {
        get
        {
            return GetValue(ViewedProgressTextProperty);
        }

        set
        {
            SetValue(ViewedProgressTextProperty, value);
        }
    }

    public bool HasViewedProgress
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ViewedProgressText);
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

    public Uri? FallbackLinkUrl
    {
        get
        {
            return GetValue(FallbackLinkUrlProperty);
        }

        set
        {
            SetValue(FallbackLinkUrlProperty, value);
        }
    }

    public string FallbackLinkLabel
    {
        get
        {
            return GetValue(FallbackLinkLabelProperty);
        }

        set
        {
            SetValue(FallbackLinkLabelProperty, value);
        }
    }

    public ICommand? FallbackLinkCommand
    {
        get
        {
            return GetValue(FallbackLinkCommandProperty);
        }

        set
        {
            SetValue(FallbackLinkCommandProperty, value);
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

    public ICommand? OpenLocalFileCommand
    {
        get
        {
            return GetValue(OpenLocalFileCommandProperty);
        }

        set
        {
            SetValue(OpenLocalFileCommandProperty, value);
        }
    }

    public ICommand? OpenRemoteFileCommand
    {
        get
        {
            return GetValue(OpenRemoteFileCommandProperty);
        }

        set
        {
            SetValue(OpenRemoteFileCommandProperty, value);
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
        if (change.Property == ShowFileTreeProperty
            || change.Property == IsFileTreeExpandedProperty
            || change.Property == HasFilesProperty)
        {
            RaisePropertyChanged(IsTreePanelVisibleProperty, !IsTreePanelVisible, IsTreePanelVisible);
        }
        else if (change.Property == ViewedProgressTextProperty)
        {
            RaisePropertyChanged(HasViewedProgressProperty, !HasViewedProgress, HasViewedProgress);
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
        if (sender is not Button { Tag: Uri url, })
        {
            return;
        }

        if (OpenRemoteFileCommand is { } command && command.CanExecute(url))
        {
            command.Execute(url);
            return;
        }

        if (TopLevel.GetTopLevel(this) is not { } top || url.Scheme is not ("https" or "http"))
        {
            return;
        }

        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }
}