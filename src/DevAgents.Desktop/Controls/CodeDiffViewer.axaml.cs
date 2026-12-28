// -----------------------------------------------------------------------
// <copyright file="CodeDiffViewer.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections;
using System.Collections.Specialized;
using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Media;

using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Controls;

internal sealed partial class CodeDiffViewer : UserControl
{
    public static readonly StyledProperty<TaskDeliveryDiffFileItem?> SelectedFileProperty =
        AvaloniaProperty.Register<CodeDiffViewer, TaskDeliveryDiffFileItem?>(nameof(SelectedFile));

    public static readonly DirectProperty<CodeDiffViewer, bool> HasSelectedFileProperty =
        AvaloniaProperty.RegisterDirect<CodeDiffViewer, bool>(
            nameof(HasSelectedFile),
            o => o.HasSelectedFile);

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

    public static readonly StyledProperty<ICommand?> PreviousFileCommandProperty =
        AvaloniaProperty.Register<CodeDiffViewer, ICommand?>(nameof(PreviousFileCommand));

    public static readonly StyledProperty<ICommand?> NextFileCommandProperty =
        AvaloniaProperty.Register<CodeDiffViewer, ICommand?>(nameof(NextFileCommand));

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

    public static readonly StyledProperty<bool> IsWordWrapEnabledProperty =
        AvaloniaProperty.Register<CodeDiffViewer, bool>(
            nameof(IsWordWrapEnabled),
            defaultValue: false,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly DirectProperty<CodeDiffViewer, TextWrapping> CodeLineTextWrappingProperty =
        AvaloniaProperty.RegisterDirect<CodeDiffViewer, TextWrapping>(
            nameof(CodeLineTextWrapping),
            o => o.CodeLineTextWrapping);

    public static readonly DirectProperty<CodeDiffViewer, ScrollBarVisibility> DiffHorizontalScrollBarVisibilityProperty =
        AvaloniaProperty.RegisterDirect<CodeDiffViewer, ScrollBarVisibility>(
            nameof(DiffHorizontalScrollBarVisibility),
            o => o.DiffHorizontalScrollBarVisibility);

    private bool _syncingTreeSelection;

    private INotifyCollectionChanged? _treeItemsNotifier;

    public CodeDiffViewer()
    {
        InitializeComponent();
    }

    public TaskDeliveryDiffFileItem? SelectedFile
    {
        get
        {
            return GetValue(SelectedFileProperty);
        }

        set
        {
            SetValue(SelectedFileProperty, value);
        }
    }

    public bool HasSelectedFile
    {
        get
        {
            return SelectedFile is not null;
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

    public ICommand? PreviousFileCommand
    {
        get
        {
            return GetValue(PreviousFileCommandProperty);
        }

        set
        {
            SetValue(PreviousFileCommandProperty, value);
        }
    }

    public ICommand? NextFileCommand
    {
        get
        {
            return GetValue(NextFileCommandProperty);
        }

        set
        {
            SetValue(NextFileCommandProperty, value);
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

    public bool IsWordWrapEnabled
    {
        get
        {
            return GetValue(IsWordWrapEnabledProperty);
        }

        set
        {
            SetValue(IsWordWrapEnabledProperty, value);
        }
    }

    public TextWrapping CodeLineTextWrapping
    {
        get
        {
            return IsWordWrapEnabled ? TextWrapping.Wrap : TextWrapping.NoWrap;
        }
    }

    public ScrollBarVisibility DiffHorizontalScrollBarVisibility
    {
        get
        {
            return IsWordWrapEnabled ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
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
        else if (change.Property == IsWordWrapEnabledProperty)
        {
            var prevWrap = change.OldValue is true ? TextWrapping.Wrap : TextWrapping.NoWrap;
            var prevScroll = change.OldValue is true ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            RaisePropertyChanged(CodeLineTextWrappingProperty, prevWrap, CodeLineTextWrapping);
            RaisePropertyChanged(DiffHorizontalScrollBarVisibilityProperty, prevScroll, DiffHorizontalScrollBarVisibility);
        }
        else if (change.Property == SelectedFileProperty)
        {
            RaisePropertyChanged(HasSelectedFileProperty, !HasSelectedFile, HasSelectedFile);
            SyncTreeSelection();
        }
        else if (change.Property == FileTreeItemsProperty)
        {
            if (_treeItemsNotifier is not null)
            {
                _treeItemsNotifier.CollectionChanged -= OnTreeItemsCollectionChanged;
            }

            _treeItemsNotifier = change.NewValue as INotifyCollectionChanged;
            if (_treeItemsNotifier is not null)
            {
                _treeItemsNotifier.CollectionChanged += OnTreeItemsCollectionChanged;
            }

            SyncTreeSelection();
        }
    }

    private void OnTreeItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        SyncTreeSelection();
    }

    private void SyncTreeSelection()
    {
        if (FileTreeItems is not IEnumerable<CodeDiffFileTreeItem> roots)
        {
            return;
        }

        _syncingTreeSelection = true;
        try
        {
            DiffFileTree.SelectedItem = CodeDiffFileTreeBuilder.FindFileNode(roots, SelectedFile?.Path);
        }
        finally
        {
            _syncingTreeSelection = false;
        }
    }

    private void OnDiffFileTreeSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (_syncingTreeSelection)
        {
            return;
        }

        if (DiffFileTree.SelectedItem is not CodeDiffFileTreeItem { IsFile: true, } fileNode
            || SelectTreeFileCommand is not { } command
            || !command.CanExecute(fileNode))
        {
            return;
        }

        command.Execute(fileNode);
    }

    private void OnToggleWordWrapClick(object? sender, RoutedEventArgs args)
    {
        IsWordWrapEnabled = !IsWordWrapEnabled;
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