// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

using MarkView.Avalonia;

namespace DevAgents.Desktop.Views;

internal sealed partial class WorkspaceBrowserView : UserControl
{
    private Point? _annotationPointerStart;

    private (string Quote, int? Offset)? _pendingAnnotation;

    public WorkspaceBrowserView()
    {
        InitializeComponent();
        PopupCoordinator.Register(ProjectConnectionPicker.Flyout);
        PopupCoordinator.Register(TaskStatusFilterButton.Flyout);
        ScrollBarAutoReveal.Attach(IssuesScrollViewer, IssueViewport);
        var headers = new IssueStickyHeaders(IssuesScrollViewer, IssueList, StickyIssueRows);
        StickyIssueRows.ItemsSource = headers.Rows;
        StickyIssueRows.PointerWheelChanged += (_, args) =>
        {
            IssuesScrollViewer.Offset = new(0, IssuesScrollViewer.Offset.Y - (args.Delta.Y * 48));
            args.Handled = true;
        };
        ScrollBarAutoReveal.Attach(AggregateTasksScrollViewer);
        ScrollBarAutoReveal.Attach(ProjectTasksScrollViewer);
        IssueHighlights.Attach(IssueBodyMarkdown);
        AddHandler(PointerPressedEvent, DismissAnnotationPopupOutside, RoutingStrategies.Tunnel, true);
        IssueAnnotationsPane.PropertyChanged += AnnotationPaneVisibilityChanged;
        IssueBodyMarkdown.AddHandler(PointerPressedEvent, IssuePointerPressed, RoutingStrategies.Tunnel, true);
        IssueBodyMarkdown.AddHandler(PointerReleasedEvent, IssuePointerReleased, RoutingStrategies.Bubble, true);
        IssueBodyMarkdown.SelectionChanged += IssueSelectionChanged;
        IssueDetailPage.PropertyChanged += ClearIssueHighlightsWhenClosed;
    }

    internal static bool CanOpenIssueUrl(Uri? url, ProjectObservation? project)
    {
        if (url is null || project is null || !string.IsNullOrEmpty(url.UserInfo))
        {
            return false;
        }

        if (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp)
        {
            return false;
        }

        var apiUri = project.Registration.Identity.ApiBaseUri;
        if (project.Registration.Identity.Provider == RepositoryPlatform.GitHub
            && string.Equals(apiUri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase))
        {
            return url.Scheme == Uri.UriSchemeHttps
                && string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(url.Host, apiUri.Host, StringComparison.OrdinalIgnoreCase)
            && url.Port == apiUri.Port;
    }

    private void SelectEntry(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: WorkspaceProjectEntry entry, })
        {
            return;
        }

        model.SelectEntryCommand.Execute(entry);
    }

    private void ChooseHeaderConnection(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: ConnectionObservation connection, })
        {
            return;
        }

        ProjectConnectionPicker.Flyout?.Hide();
        model.ChooseProjectConnectionCommand.Execute(connection);
    }

    private void AddHeaderConnection(object? sender, RoutedEventArgs args)
    {
        ProjectConnectionPicker.Flyout?.Hide();
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        model.AddProjectConnectionCommand.Execute(null);
    }

    private void InheritHeaderConnection(object? sender, RoutedEventArgs args)
    {
        ProjectConnectionPicker.Flyout?.Hide();
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        model.InheritScopeConnectionCommand.Execute(null);
    }

    private async void OpenProjectRepository(object? sender, RoutedEventArgs args)
    {
        await NavigationLinks.OpenRepositoryAsync(this, (DataContext as WorkspaceBrowserViewModel)?.SelectedRepositoryUrl)
            .ConfigureAwait(true);
    }

    private async void OpenProjectFolder(object? sender, RoutedEventArgs args)
    {
        await NavigationLinks.OpenFolderAsync(this, (DataContext as WorkspaceBrowserViewModel)?.ActiveDirectory).ConfigureAwait(true);
    }

    private void ToggleIssueSelection(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || sender is not CheckBox { DataContext: ObservedIssue issue, IsChecked: bool isChecked, })
        {
            return;
        }

        model.SetIssueChecked(issue, isChecked);
    }

    private void FilterIssueMetadata(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || sender is not Button { Tag: string qualifier, CommandParameter: string value, })
        {
            return;
        }

        model.Search = IssueQuery.Engine.Toggle(model.Search, new(qualifier, value));
    }

    private async void OpenIssueTitle(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: ObservedIssue issue, })
        {
            return;
        }

        args.Handled = true;
        await model.OpenScopeIssueAsync(issue).ConfigureAwait(true);
    }

    private void AddIssueAnnotation(object? sender, RoutedEventArgs args)
    {
        if (_pendingAnnotation is not { } selection || DataContext is not WorkspaceBrowserViewModel model
            || model.AddIssueAnnotationComment(selection.Quote, selection.Offset) is not { } item)
        {
            return;
        }

        AnnotationSelectionPopup.IsVisible = false;
        _pendingAnnotation = null;
        IssueBodyMarkdown.ClearSelection();
        SelectAnnotationCard(item);
    }

    private void AnnotationPaneVisibilityChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property != IsVisibleProperty)
        {
            return;
        }

        if (!IssueAnnotationsPane.IsVisible)
        {
            SetAnnotationSelection(null);
        }

        var column = IssueContentColumns.ColumnDefinitions[2];
        column.MinWidth = IssueAnnotationsPane.IsVisible ? 140 : 0;
        column.Width = IssueAnnotationsPane.IsVisible ? new(1, GridUnitType.Star) : new(0);
    }

    private void IssuePointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (!args.GetCurrentPoint(IssueBodyMarkdown).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _annotationPointerStart = args.GetPosition(IssueHighlights);
        AnnotationSelectionPopup.IsVisible = false;
        _pendingAnnotation = null;
    }

    private void IssuePointerReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (args.InitialPressMouseButton != MouseButton.Left || _annotationPointerStart is not { } start)
        {
            return;
        }

        var end = args.GetPosition(IssueHighlights);
        _annotationPointerStart = null;
        Dispatcher.UIThread.Post(() =>
        {
            if (IssueBodyMarkdown.HasSelection)
            {
                ShowAnnotationPopup(start, end);
            }
            else if (Math.Abs(end.X - start.X) < 5 && Math.Abs(end.Y - start.Y) < 5)
            {
                if (IssueHighlights.AnnotationAt(end) is { } item)
                {
                    SelectAnnotationCard(item);
                }
                else
                {
                    FinishIssueAnnotation(this, args);
                }
            }
        });
    }

    private void IssueSelectionChanged(object? sender, MarkdownSelectionChangedEventArgs args)
    {
        if (!IssueBodyMarkdown.HasSelection)
        {
            AnnotationSelectionPopup.IsVisible = false;
            _pendingAnnotation = null;
            return;
        }

        if (args.IsSelecting || _annotationPointerStart is not null)
        {
            return;
        }

        ShowAnnotationPopup(null, null);
    }

    private void ShowAnnotationPopup(Point? start, Point? end)
    {
        var selected = IssueBodyMarkdown.GetSelectedText();
        if (DataContext is not WorkspaceBrowserViewModel { CanEditIssueAnnotations: true, } || string.IsNullOrWhiteSpace(selected))
        {
            return;
        }

        _pendingAnnotation = (selected, IssueHighlights.CaptureOffset(selected, start, end));
        var anchor = end ?? new Point(12, 12);
        AnnotationSelectionPopup.IsVisible = true;
        AddIssueAnnotationButton.Measure(Size.Infinity);
        var size = AddIssueAnnotationButton.DesiredSize;
        Canvas.SetLeft(AddIssueAnnotationButton, Math.Clamp(anchor.X, 0, Math.Max(0, IssueDocumentPane.Bounds.Width - size.Width)));
        Canvas.SetTop(AddIssueAnnotationButton, Math.Clamp(anchor.Y + 8, 0, Math.Max(0, IssueDocumentPane.Bounds.Height - size.Height)));
    }

    private void DismissAnnotationPopupOutside(object? sender, PointerPressedEventArgs args)
    {
        if (args.Source is Visual source
            && (source == AddIssueAnnotationButton || source.GetVisualAncestors().Contains(AddIssueAnnotationButton)))
        {
            return;
        }

        AnnotationSelectionPopup.IsVisible = false;
        _pendingAnnotation = null;
    }

    private void IssueBadgeTapped(object? sender, TappedEventArgs args)
    {
        if (args.Source is not Border { DataContext: IssueAnnotationCommentViewModel item, })
        {
            return;
        }

        SelectAnnotationCard(item);
        args.Handled = true;
    }

    private void AnnotationPaneTapped(object? sender, TappedEventArgs args)
    {
        if (!AnnotationInteraction.IsBackground(args.Source))
        {
            return;
        }

        FinishIssueAnnotation(sender, args);
    }

    private void AnnotationCardTapped(object? sender, TappedEventArgs args)
    {
        if (sender is not Border card || !AnnotationInteraction.IsCardTap(args.Source, card))
        {
            return;
        }

        if (card.DataContext is IssueAnnotationCommentViewModel item)
        {
            SelectAnnotationCard(item);
            IssueHighlights.Locate(item);
        }
        else
        {
            SelectGeneralAnnotation(sender, args);
        }

        args.Handled = true;
    }

    private void AnnotationEditorFocused(object? sender, RoutedEventArgs args)
    {
        if (sender is MarkdownEditableField { DataContext: IssueAnnotationCommentViewModel item, })
        {
            if (!item.IsSelected)
            {
                SetAnnotationSelection(item);
                IssueHighlights.Locate(item);
            }
        }
        else
        {
            SetAnnotationSelection(null, true);
        }
    }

    private void SelectGeneralAnnotation(object? sender, RoutedEventArgs args)
    {
        SetAnnotationSelection(null, true);
        IssueAnnotationEditor.FocusEditor();
    }

    private void FinishIssueAnnotation(object? sender, RoutedEventArgs args)
    {
        SetAnnotationSelection(null);
        if (!IssueAnnotationsPane.IsKeyboardFocusWithin)
        {
            return;
        }

        TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
    }

    private void SetAnnotationSelection(IssueAnnotationCommentViewModel? item, bool general = false)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        model.IsGeneralAnnotationSelected = general;
        foreach (var comment in model.IssueAnnotationComments)
        {
            comment.IsSelected = comment == item;
        }

        IssueHighlights.UpdateSelection();
    }

    private void SelectAnnotationCard(IssueAnnotationCommentViewModel item)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        model.HideIssueAnnotations = false;
        SetAnnotationSelection(item);
        Dispatcher.UIThread.Post(() =>
        {
            if (!item.IsSelected)
            {
                return;
            }

            var editor = IssueAnnotationsPane.GetVisualDescendants().OfType<MarkdownEditableField>()
                .FirstOrDefault(control => control.DataContext == item);
            editor?.FocusEditor();
            editor?.GetVisualAncestors().OfType<Border>()
                .FirstOrDefault(border => border.Classes.Contains("annotationCard"))?.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    private void PreviousAnnotation(object? sender, RoutedEventArgs args)
    {
        StepAnnotation(-1);
    }

    private void NextAnnotation(object? sender, RoutedEventArgs args)
    {
        StepAnnotation(1);
    }

    private void StepAnnotation(int direction)
    {
        if (DataContext is not WorkspaceBrowserViewModel { HasIssueAnnotationItems: true, } model)
        {
            return;
        }

        var comments = model.IssueAnnotationComments.ToArray();
        var generalOffset = model.HasGeneralIssueAnnotation ? 1 : 0;
        var current = Array.FindIndex(comments, item => item.IsSelected);
        if (current >= 0)
        {
            current += generalOffset;
        }
        else if (model.IsGeneralAnnotationSelected)
        {
            current = 0;
        }

        var count = model.IssueAnnotationCount;
        var next = (current + direction + count) % count;
        if (current < 0)
        {
            next = direction > 0 ? 0 : count - 1;
        }

        if (next < generalOffset)
        {
            SetAnnotationSelection(null, true);
            IssueAnnotationEditor.BringIntoView();
            IssueAnnotationEditor.FocusEditor();
            return;
        }

        var item = comments[next - generalOffset];
        SelectAnnotationCard(item);
        IssueHighlights.Locate(item);
    }

    private void ClearIssueHighlightsWhenClosed(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property != IsVisibleProperty || IssueDetailPage.IsVisible)
        {
            return;
        }

        IssueBodyMarkdown.ClearSelection();
        AnnotationSelectionPopup.IsVisible = false;
        _pendingAnnotation = null;
        _annotationPointerStart = null;
    }

    private void LocateIssueAnnotation(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: IssueAnnotationCommentViewModel item, })
        {
            return;
        }

        SelectAnnotationCard(item);
        IssueHighlights.Locate(item);
    }

    private void OpenTaskBranchFilter(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button button || DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        OpenTaskFilter(button, model.TaskBranchOptions, model.FilterTaskBranchCommand);
    }

    private void OpenTaskProjectFilter(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button button || DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        OpenTaskFilter(button, model.TaskProjectOptions, model.FilterTaskProjectCommand);
    }

    private static void OpenTaskFilter(Button button, IReadOnlyList<string> options, System.Windows.Input.ICommand command)
    {
        var input = new TextBox() { PlaceholderText = Localization.Issues.FilterSearch, };
        var list = new ListBox() { ItemsSource = options, MaxHeight = 250, };
        list.Classes.Add("issueFilterOptions");
        var empty = new TextBlock() { Text = Localization.Issues.NoFilterValues, IsVisible = options.Count == 0, };
        empty.Classes.Add("muted");
        var panel = new StackPanel() { Width = 240, Spacing = 4, Children = { input, list, empty, }, };
        var flyout = new WorkspaceFlyout() { IsCompact = true, Content = panel, Placement = PlacementMode.BottomEdgeAlignedLeft, };
        input.TextChanged += (_, _) =>
        {
            var matches = options.Where(branch => branch.Contains(input.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
            list.ItemsSource = matches;
            empty.IsVisible = matches.Length == 0;
        };
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not string branch)
            {
                return;
            }

            command.Execute(branch);
            flyout.Hide();
        };
        flyout.ShowAt(button);
        input.Focus();
    }

    private async void OpenIssue(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        var issue = (sender as Button)?.DataContext as ObservedIssue
            ?? (model.IsIssueDetailOpen ? model.IssueDetailSource : model.SelectedIssue);
        var url = (sender as Button)?.DataContext is IssueRelationshipRow row ? row.Link.Url : issue?.Issue.Url;
        if (issue is null || url is null || !CanOpenIssueUrl(url, model.IssueProject(issue))
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        args.Handled = true;
        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }
}