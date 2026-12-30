// -----------------------------------------------------------------------
// <copyright file="PopupCoordinatorTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

using Material.Icons;
using Material.Icons.Avalonia;

namespace DevAgents.Tests;

internal sealed class PopupCoordinatorTests
{
    [Test]
    public async Task TreeRightClickOpensActionsWithoutChangingSelectionAsync()
    {
        using var workspace = new WorkspaceFixture();
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            string[] entries = ["first", "second",];
            var tree = new TreeView() { ItemsSource = entries, SelectedItem = "first", };
            object? clicked = null;
            NavigationTreeInput.Attach(tree, (anchor, node) =>
            {
                clicked = node;
                NavigationPopups.ShowRepositoryActions(anchor, MaterialIconKind.Github, new Uri("https://github.com/owner/repo"),
                    workspace.Root);
            });
            var window = new Window() { Content = tree, Width = 400, Height = 300, };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var target = tree.GetVisualDescendants().OfType<TreeViewItem>().Single(item => Equals(item.DataContext, "second"));
                var label = target.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "second");
                var point = label.TranslatePoint(new Point(12, label.Bounds.Height / 2), window)!.Value;
                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Right);
                window.MouseUp(point, MouseButton.Right);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(clicked).IsEqualTo("second");
                await Assert.That(tree.SelectedItem).IsEqualTo("first");
                var menu = (Flyout)PopupCoordinator.Active!;
                var surface = (Border)menu.Content!;
                var icons = ((StackPanel)surface.Child!).Children.OfType<Button>()
                    .Select(button => ((MaterialIcon)button.Content!).Kind!.Value);
                await Assert.That(icons.ToArray()).IsEquivalentTo([MaterialIconKind.Github, MaterialIconKind.FolderOpenOutline,]);
                await Assert.That(menu.IsOpen).IsTrue();
                PopupCoordinator.CloseActive();
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(tree.SelectedItem).IsEqualTo("second");
            }
            finally
            {
                PopupCoordinator.CloseActive();
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task SettingsConnectionPopupDismissesAndInheritanceSwitchUpdatesEditorAsync()
    {
        using var workspace = new WorkspaceFixture();
        await workspace.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(workspace.Service);
            var view = new WorkspaceBrowserView() { DataContext = model, };
            var blank = new Border() { Height = 70, Background = Brushes.Transparent, };
            var panel = new Grid() { RowDefinitions = new("*,Auto"), };
            Grid.SetRow(blank, 1);
            panel.Children.Add(view);
            panel.Children.Add(blank);
            var window = new Window() { Width = 900, Height = 650, Content = panel, };
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            window.Show();
            try
            {
                model.SelectEntryCommand.Execute(model.Groups.SelectMany(group => group.AllProjects).Single());
                model.SelectedProjectTab = 3;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var picker = view.FindControl<Button>("ProjectConnectionPicker")!;
                var connection = (WorkspaceFlyout)picker.Flyout!;
                await Assert.That(connection.FlyoutPresenterClasses.Contains("workspacePopup")).IsTrue();
                var setting = view.FindControl<InheritedSettingRow>("IntervalInheritanceMode")!;
                await Assert.That(setting.Description).IsNotNullOrEmpty();
                var inheritance = setting.FindControl<Button>("InheritanceSwitch")!;
                connection.ShowAt(picker);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(connection.IsOpen).IsTrue();
                await Assert.That(window.OpenedPopups.Single(popup => popup.IsOpen).ShouldUseOverlayLayer).IsFalse();

                ClickBlank(window, blank);
                await Assert.That(connection.IsOpen).IsFalse();

                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (!model.IsScopeSettingsReady && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                var interval = view.FindControl<TextBox>("IntervalInput")!;
                var parentValue = model.Interval;
                await Assert.That(model.InheritInterval).IsTrue();
                await Assert.That(interval.IsEnabled).IsFalse();
                ClickControl(inheritance);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.InheritInterval).IsFalse();
                await Assert.That(interval.IsEnabled).IsTrue();
                model.Interval = "42";
                ClickControl(inheritance);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.InheritInterval).IsTrue();
                await Assert.That(interval.IsEnabled).IsFalse();
                await Assert.That(model.Interval).IsEqualTo(parentValue);

                model.Status = "Connection error";
                model.ObjectReferenceDiagnostic = "Reference warning";
                model.PreparationMessage = "Preparation information";
                model.TaskActionError = "Task control error";
                await Assert.That(model.ScopeDiagnostics.Any(item => item.IsError && item.Message == "Task control error")).IsTrue();
                model.TaskActionError = "";
                await Assert.That(model.ScopeDiagnostics.Any(item => item.Message == "Task control error")).IsFalse();
                var indicator = view.FindControl<ScopeDiagnosticsButton>("ProjectDiagnosticsIndicator")!;
                var diagnostics = indicator.FindControl<Button>("DiagnosticsButton")!;
                await Assert.That(diagnostics.Flyout is WorkspaceFlyout { IsCompact: true, }).IsTrue();
                await Assert.That(model.ScopeDiagnostics.First().IsError).IsTrue();
                await Assert.That(model.ScopeDiagnostics.Any(item => item.IsWarning && item.Message == "Reference warning")).IsTrue();
                await Assert.That(model.ScopeDiagnostics.Any(item => item.IsInfo && item.Message == "Preparation information")).IsTrue();
                diagnostics.Flyout!.ShowAt(diagnostics);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(diagnostics.Flyout.IsOpen).IsTrue();
                await Assert.That(((Border)((Flyout)diagnostics.Flyout).Content!).Width).IsEqualTo(510);
                ClickBlank(window, blank);
                await Assert.That(diagnostics.Flyout.IsOpen).IsFalse();
            }
            finally
            {
                PopupCoordinator.CloseActive();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task MainWindowOpensTaskStatusTooltipAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var window = new MainWindow();
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var button = window.StatusBar.FindControl<Button>("TaskStatusSummaryButton")!;
                ToolTip.SetIsOpen(button, true);
                await Assert.That(ToolTip.GetIsOpen(button)).IsTrue();
                ToolTip.SetIsOpen(button, false);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task TooltipTimerCannotOpenWithoutAnOverlayHostAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var target = new Button() { Content = "Settings", };
            ToolTip.SetTip(target, "Open settings");
            ToolTip.SetShouldUseOverlayLayer(target, true);
            var window = new Window()
            {
                Width = 360,
                Height = 240,
                Template = new FuncControlTemplate<Window>((_, _) => target),
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                await Assert.That(target.IsEffectivelyVisible).IsTrue();
                await Assert.That(TopLevel.GetTopLevel(target)).IsEqualTo(window);
                ToolTip.SetIsOpen(target, true);
                await Assert.That(ToolTip.GetIsOpen(target)).IsFalse();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task DelayedTooltipOpeningChecksTheCurrentHostAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var target = new Button() { Content = "Settings", };
            ToolTip.SetTip(target, "Open settings");
            var window = new Window() { Width = 360, Height = 240, Content = target, };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var active = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, target);
                target.RaiseEvent(active);
                await Assert.That(active.Cancel).IsFalse();

                window.Content = null;
                var delayed = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, target);
                target.RaiseEvent(delayed);
                await Assert.That(delayed.Cancel).IsTrue();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task NestedDropdownRetainsItsParentAndBothDismissOutsideAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var combo = new ComboBox() { Width = 150, };
            combo.Items.Add("First");
            combo.Items.Add("Second");
            combo.SelectedIndex = 0;
            var flyout = new Flyout() { Content = combo, };
            PopupCoordinator.Register(flyout);
            var anchor = new Button() { Content = "Filter", Flyout = flyout, };
            var blank = new Border() { Background = Brushes.Transparent, };
            var panel = new Grid() { RowDefinitions = new("Auto,*"), };
            Grid.SetRow(blank, 1);
            panel.Children.Add(anchor);
            panel.Children.Add(blank);
            var window = new Window() { Width = 500, Height = 400, Content = panel, };
            window.Show();
            try
            {
                flyout.ShowAt(anchor);
                Dispatcher.UIThread.RunJobs();
                combo.IsDropDownOpen = true;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(flyout.IsOpen).IsTrue();
                await Assert.That(combo.IsDropDownOpen).IsTrue();

                ClickBlank(window, blank);
                await Assert.That(flyout.IsOpen).IsFalse();
                await Assert.That(combo.IsDropDownOpen).IsFalse();
            }
            finally
            {
                PopupCoordinator.CloseActive();
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task HoverTooltipDoesNotDismissTheWorkspaceActionsPopupAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var action = new Button() { Content = "Rename", };
            ToolTip.SetTip(action, "Rename workspace");
            var flyout = new Flyout() { Content = action, };
            PopupCoordinator.Register(flyout);
            var anchor = new Button() { Content = "Workspace", Flyout = flyout, };
            var window = new Window() { Width = 500, Height = 400, Content = anchor, };
            window.Show();
            try
            {
                flyout.ShowAt(anchor);
                Dispatcher.UIThread.RunJobs();
                ToolTip.SetIsOpen(action, true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(flyout.IsOpen).IsTrue();
                await Assert.That(ToolTip.GetIsOpen(action)).IsTrue();
            }
            finally
            {
                ToolTip.SetIsOpen(action, false);
                PopupCoordinator.CloseActive();
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task BreadcrumbSubmenuRetainsItsParentAndDismissesOutsideAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var group = new MenuItem() { Header = "Group", };
            group.Items.Add(new MenuItem() { Header = "Project", });
            var menu = new MenuFlyout();
            menu.Items.Add(group);
            PopupCoordinator.Register(menu);
            var anchor = new Button() { Content = "Workspace", Flyout = menu, };
            var blank = new Border() { Background = Brushes.Transparent, };
            var panel = new Grid() { RowDefinitions = new("Auto,*"), };
            Grid.SetRow(blank, 1);
            panel.Children.Add(anchor);
            panel.Children.Add(blank);
            var window = new Window() { Width = 500, Height = 400, Content = panel, };
            window.Show();
            try
            {
                menu.ShowAt(anchor);
                Dispatcher.UIThread.RunJobs();
                group.IsSubMenuOpen = true;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(menu.IsOpen).IsTrue();
                await Assert.That(group.IsSubMenuOpen).IsTrue();
                ClickBlank(window, blank);
                await Assert.That(menu.IsOpen).IsFalse();
                await Assert.That(group.IsSubMenuOpen).IsFalse();
            }
            finally
            {
                PopupCoordinator.CloseActive();
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task WorkspaceActionsBreadcrumbAndSearchPopupsCloseFromBlankSurfaceAsync()
    {
        using var workspace = new WorkspaceFixture();
        await workspace.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(workspace.Service);
            var editor = new IssueQueryEditor() { DataContext = model, };
            var anchor = new Button() { Content = "Workspace", };
            var blank = new Border() { Background = Brushes.Transparent, };
            var panel = new Grid() { RowDefinitions = new("Auto,Auto,*"), };
            Grid.SetRow(editor, 1);
            Grid.SetRow(blank, 2);
            panel.Children.Add(anchor);
            panel.Children.Add(editor);
            panel.Children.Add(blank);
            var window = new Window() { Width = 700, Height = 500, Content = panel, };
            window.Show();
            try
            {
                NavigationPopups.ShowWorkspaceActions(anchor, workspace.Root, () => { }, () => Task.CompletedTask);
                Dispatcher.UIThread.RunJobs();
                var actions = PopupCoordinator.Active!;
                await Assert.That(actions.IsOpen).IsTrue();
                var surface = (Border)((Flyout)actions).Content!;
                var icons = ((StackPanel)surface.Child!).Children.OfType<Button>()
                    .Select(button => ((MaterialIcon)button.Content!).Kind!.Value);
                await Assert.That(icons.ToArray()).IsEquivalentTo([
                    MaterialIconKind.FolderOpenOutline, MaterialIconKind.PencilOutline, MaterialIconKind.DeleteOutline,
                ]);
                await Assert.That(((ISolidColorBrush)surface.Background!).Color.A).IsEqualTo((byte)255);
                await Assert.That(surface.BorderThickness.Left).IsEqualTo(1);
                ClickBlank(window, blank);
                await Assert.That(actions.IsOpen).IsFalse();

                NavigationPopups.ShowBreadcrumbChoices(anchor, [new WorkspaceBreadcrumb("Workspace", null,
                    Children: () => Task.FromResult<IReadOnlyList<WorkspaceBreadcrumb>>([new("Group", null),])),]);
                Dispatcher.UIThread.RunJobs();
                var breadcrumbs = PopupCoordinator.Active!;
                await Assert.That(breadcrumbs.IsOpen).IsTrue();
                ClickBlank(window, blank);
                await Assert.That(breadcrumbs.IsOpen).IsFalse();

                var input = editor.FindControl<TextBox>("IssueSearchBox")!;
                input.Focus();
                window.KeyTextInput("author:");
                Dispatcher.UIThread.RunJobs();
                var suggestions = editor.FindControl<ListBox>("QuerySuggestions")!;

                // Keep this surface non-focusable so dismissal must use pointer placement.
                suggestions.IsVisible = true;
                window.UpdateLayout();
                ClickBlank(window, blank);
                await Assert.That(suggestions.IsVisible).IsFalse();

                var more = editor.FindControl<Button>("IssueMoreFilters")!;
                var menu = (MenuFlyout)more.Flyout!;
                menu.ShowAt(more);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(menu.IsOpen).IsTrue();
                ClickBlank(window, blank);
                await Assert.That(menu.IsOpen).IsFalse();
            }
            finally
            {
                PopupCoordinator.CloseActive();
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task BreadcrumbMenuUsesLazyNativeSubmenusAndSearchesBoundedResultsAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var loaded = 0;
            var opened = 0;
            var choices = new WorkspaceBreadcrumb[]
            {
                new("Project", new CommunityToolkit.Mvvm.Input.RelayCommand(() => opened = -1), Children: () =>
                {
                    loaded++;
                    return Task.FromResult<IReadOnlyList<WorkspaceBreadcrumb>>(Enumerable.Range(1, 20)
                        .Select(index => new WorkspaceBreadcrumb($"Issue {index}",
                            new CommunityToolkit.Mvvm.Input.RelayCommand(() => opened = index))).ToArray());
                }),
            };
            var anchor = new Button() { Content = "Project", };
            var blank = new Border() { Background = Brushes.Transparent, };
            var panel = new Grid() { RowDefinitions = new("Auto,*"), };
            Grid.SetRow(blank, 1);
            panel.Children.Add(anchor);
            panel.Children.Add(blank);
            var window = new Window() { Width = 800, Height = 600, Content = panel, };
            window.Show();
            try
            {
                NavigationPopups.ShowBreadcrumbChoices(anchor, choices);
                Dispatcher.UIThread.RunJobs();
                var menu = (MenuFlyout)PopupCoordinator.Active!;
                var branch = menu.Items.OfType<MenuItem>().Single();
                await Assert.That(branch.Header is Button).IsFalse();
                await Assert.That(loaded).IsEqualTo(0);
                branch.IsSubMenuOpen = true;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(loaded).IsEqualTo(1);
                var search = branch.Items.OfType<MenuItem>().Select(item => item.Header).OfType<TextBox>().Single();
                await Assert.That(branch.Items.OfType<MenuItem>().Count(item => item.IsVisible)).IsLessThan(14);
                var next = branch.Items.OfType<MenuItem>().Single(item => item is { Header: string, IsVisible: true, });
                next.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var labels = branch.Items.OfType<MenuItem>().Select(item => item.Header).OfType<TextBlock>()
                    .Where(text => text.Text?.StartsWith("Issue ", StringComparison.Ordinal) == true).Select(text => text.Text!).ToArray();
                await Assert.That(labels).IsEquivalentTo(Enumerable.Range(10, 9).Select(index => $"Issue {index}"));
                search.Text = " ";
                Dispatcher.UIThread.RunJobs();
                search.Text = "";
                Dispatcher.UIThread.RunJobs();
                var unchangedLabels = branch.Items.OfType<MenuItem>().Select(item => item.Header).OfType<TextBlock>()
                    .Where(text => text.Text?.StartsWith("Issue ", StringComparison.Ordinal) == true).Select(text => text.Text!).ToArray();
                await Assert.That(unchangedLabels).IsEquivalentTo(labels);
                search.Text = "Issue 17";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(menu.IsOpen).IsTrue();
                await Assert.That(branch.IsSubMenuOpen).IsTrue();
                await Assert.That(branch.Items.OfType<MenuItem>().Select(item => item.Header).OfType<TextBlock>()
                    .Count(text => text.Text?.StartsWith("Issue ", StringComparison.Ordinal) == true)).IsEqualTo(1);
                var match = branch.Items.OfType<MenuItem>().Single(item => item.Header is TextBlock { Text: "Issue 17", });
                await Assert.That(ToolTip.GetTip(branch)).IsNull();
                await Assert.That(ToolTip.GetTip(match)).IsNull();
                match.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Assert.That(opened).IsEqualTo(17);
                await Assert.That(menu.IsOpen).IsFalse();

                NavigationPopups.ShowBreadcrumbChoices(anchor, choices);
                Dispatcher.UIThread.RunJobs();
                menu = (MenuFlyout)PopupCoordinator.Active!;
                branch = menu.Items.OfType<MenuItem>().Single();
                ClickControl(branch);
                await Assert.That(opened).IsEqualTo(-1);
                await Assert.That(menu.IsOpen).IsFalse();
            }
            finally
            {
                PopupCoordinator.CloseActive();
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static void ClickBlank(Window window, Control blank)
    {
        var point = blank.TranslatePoint(new Point(blank.Bounds.Width - 15, blank.Bounds.Height - 15), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void ClickControl(Control control)
    {
        var window = TopLevel.GetTopLevel(control)!;
        window.UpdateLayout();
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [Test]
    public async Task ContextMenuDismissesWhenClickingBlankAreaInsideTargetAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var menu = new ContextMenu();
            menu.Items.Add(new MenuItem() { Header = "Copy", });
            menu.Items.Add(new MenuItem() { Header = "Select all", });
            var target = new Border()
            {
                Width = 600,
                Height = 400,
                Background = Brushes.Transparent,
                ContextMenu = menu,
            };
            var window = new Window() { Width = 600, Height = 400, Content = target, };
            window.Show();
            try
            {
                window.UpdateLayout();
                menu.Open(target);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(menu.IsOpen).IsTrue();

                ClickBlank(window, target);
                await Assert.That(menu.IsOpen).IsFalse();
            }
            finally
            {
                PopupCoordinator.CloseActive();
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task MarkdownContextFlyoutDismissesWhenClickingBlankAreaAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var markdown = new MarkdownDocumentView()
            {
                Width = 600,
                Height = 400,
                Markdown = "Hello **DevAgents**",
            };
            var window = new Window() { Width = 600, Height = 400, Content = markdown, };
            window.Show();
            try
            {
                window.UpdateLayout();
                var point = new Point(40, 20);
                markdown.RaiseEvent(new ContextRequestedEventArgs() { RoutedEvent = Control.ContextRequestedEvent, });
                Dispatcher.UIThread.RunJobs();
                if (!window.OpenedPopups.Any(popup => popup.IsOpen))
                {
                    window.MouseMove(point);
                    window.MouseDown(point, MouseButton.Right);
                    window.MouseUp(point, MouseButton.Right);
                    Dispatcher.UIThread.RunJobs();
                }

                await Assert.That(window.OpenedPopups.Any(popup => popup.IsOpen)).IsTrue();

                var blankPoint = new Point(560, 360);
                window.MouseDown(blankPoint, MouseButton.Left);
                window.MouseUp(blankPoint, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(window.OpenedPopups.Any(popup => popup.IsOpen)).IsFalse();
            }
            finally
            {
                PopupCoordinator.CloseActive();
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }
}