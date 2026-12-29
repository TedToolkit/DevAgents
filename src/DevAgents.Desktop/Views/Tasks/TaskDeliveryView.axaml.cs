// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskDeliveryView : UserControl
{
    public TaskDeliveryView()
    {
        InitializeComponent();
        TrialGuide.GotFocus += (_, _) => ToolTip.SetIsOpen(TrialGuide, true);
        TrialGuide.Click += (_, _) => ToolTip.SetIsOpen(TrialGuide, true);
        TrialGuide.LostFocus += (_, _) => ToolTip.SetIsOpen(TrialGuide, false);
    }

    private void FeedbackLoaded(object? sender, RoutedEventArgs args)
    {
        if (!FeedbackHost.IsVisible || DataContext is not WorkspaceBrowserViewModel { HasQueuedFeedback: true, } browser
            || sender is not Control item || item.DataContext != browser.FeedbackEditors[^1])
        {
            return;
        }

        Dispatcher.UIThread.Post(SummaryScroll.ScrollToEnd, DispatcherPriority.Loaded);
    }

    private void ComposeFeedback(object? sender, RoutedEventArgs args)
    {
        var window = TopLevel.GetTopLevel(this) as MainWindow;
        if (DataContext is not WorkspaceBrowserViewModel browser || window is null)
        {
            return;
        }

        browser.DecisionError = window.ComposeDeliveryFeedback(FeedbackHost, (sender as Button)?.DataContext as DeliveryPreviewItem)
            ? ""
            : Localization.Disabled.WorkspaceBusy;
    }

    private void Decide(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel browser || sender is not Button button)
        {
            return;
        }

        if (TopLevel.GetTopLevel(this)?.DataContext is WorkspaceViewModel { IsComposingFeedback: true, } model
            && (model.HasChatImage || !string.IsNullOrWhiteSpace(model.Prompt) || model.IsAddingChatImages || model.IsDictating))
        {
            browser.DecisionError = Localization.ProjectSettings.SaveFeedbackFirst;
            return;
        }

        if (button.CommandParameter is "changes" && browser.FeedbackEditors.Count == 0)
        {
            ComposeFeedback(sender, args);
            return;
        }

        browser.DecideDeliveryCommand.Execute(button.CommandParameter);
    }
}