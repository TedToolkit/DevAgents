// -----------------------------------------------------------------------
// <copyright file="PrepareButtonUiTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.EngineeringTools;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

using Material.Icons;
using Material.Icons.Avalonia;

namespace DevAgents.Tests;

internal sealed class PrepareButtonUiTests
{
    [Test]
    public async Task PrimarySplitButtonKeepsReadableForegroundAndHoverBackgroundOnPointerOverAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark, })
            {
                var button = new ChoiceSplitButton()
                {
                    Classes = { "primary", },
                    Choices = [new MenuChoice("Prepare only", false),],
                    SelectedValue = false,
                    Height = 32,
                };
                var window = new Window()
                {
                    Width = 420,
                    Height = 160,
                    RequestedThemeVariant = theme,
                    Content = new StackPanel() { Children = { button, }, },
                };
                window.Show();
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();

                    var primary = button.GetVisualDescendants().OfType<Button>()
                        .First(item => item.Name == "PART_PrimaryButton");
                    var secondary = button.GetVisualDescendants().OfType<Button>()
                        .First(item => item.Name == "PART_SecondaryButton");

                    foreach (var part in new[] { primary, secondary, })
                    {
                        ((IPseudoClasses)part.Classes).Set(":pointerover", true);
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();

                        var bg = part.Background as ISolidColorBrush;
                        var fg = part.Foreground as ISolidColorBrush;
                        await Assert.That(bg).IsNotNull();
                        await Assert.That(fg).IsNotNull();
                        await Assert.That(fg!.Color).IsEqualTo(Colors.White);
                        await Assert.That(bg!.Color).IsNotEqualTo(Colors.White);
                        await Assert.That(bg.Color.A).IsEqualTo((byte)255);
                        await Assert.That(bg.Color.B).IsGreaterThan(bg.Color.R);

                        ((IPseudoClasses)part.Classes).Set(":pointerover", false);
                    }
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task PrepareMenuButtonHasShowOnDisabledToolTipAndReasonTextAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var view = new WorkspaceBrowserView();
            var window = new Window()
            {
                Width = 900,
                Height = 600,
                Content = view,
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var prepareButton = view.FindControl<ChoiceSplitButton>("PrepareMenuButton");
                await Assert.That(prepareButton).IsNotNull();
                await Assert.That(ToolTip.GetShowOnDisabled(prepareButton!)).IsTrue();
                var issuePrepBadges = view.GetVisualDescendants().OfType<Button>()
                    .Where(item => item.Name == "IssuePreparationBadge").ToArray();
                await Assert.That(issuePrepBadges.Length).IsEqualTo(0);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task TaskDetailUsesBranchComboBoxNoValidateOrBranchHeaderAndMarkdownEditableFieldsAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var detail = new TaskDetailView();
            var badge = new TaskFieldValidationBadge()
            {
                FieldArea = "Objective",
                Issues = [new("Objective needs detail", "Add outcome", "Objective"),],
                ShowAiAssist = true,
            };
            var mdField = new MarkdownEditableField()
            {
                Text = "**Bold** objective",
                IsReadOnly = false,
            };
            var tabIcon = new MaterialIcon()
            {
                Kind = MaterialIconKind.AlertCircleOutline,
                Width = 14,
                Height = 14,
            };
            var tabItem = new TabItem()
            {
                Header = new StackPanel()
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children =
                    {
                        new TextBlock() { Text = "Implementation", },
                        tabIcon,
                    },
                },
            };
            var tabs = new TabControl()
            {
                Classes = { "taskDetailTabs", },
                Items = { tabItem, },
            };
            var window = new Window()
            {
                Width = 900,
                Height = 600,
                Content = new StackPanel() { Children = { detail, badge, mdField, tabs, }, },
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                await Assert.That(detail.FindControl<ComboBox>("TaskTargetBranchSelector")).IsNotNull();
                await Assert.That(detail.FindControl<Border>("TaskConfirmationBanner")).IsNull();
                await Assert.That(detail.FindControl<Border>("FieldSuggestionBanner")).IsNull();
                await Assert.That(detail.FindControl<Button>("SaveTaskDefinitionButton")).IsNull();
                await Assert.That(detail.FindControl<Button>("ValidateTaskButton")).IsNull();
                await Assert.That(detail.FindControl<Button>("TaskTargetBranchLink")).IsNull();
                await Assert.That(detail.FindControl<Button>("AddDependencyButton")).IsNotNull();
                await Assert.That(detail.FindControl<Button>("AddRelatedIssueButton")).IsNotNull();
                await Assert.That(badge.HasIssues).IsTrue();
                await Assert.That(mdField.IsEditing).IsFalse();
                await Assert.That(tabIcon.Bounds.Width).IsGreaterThanOrEqualTo(14);
                var iconRight = tabIcon.TranslatePoint(new Point(tabIcon.Bounds.Width, 0), tabItem);
                await Assert.That(iconRight).IsNotNull();
                await Assert.That(iconRight!.Value.X).IsLessThanOrEqualTo(tabItem.Bounds.Width + 0.5);

                var actionButton = detail.FindControl<TaskActionButton>("TaskDetailActionButton")
                    ?? detail.GetVisualDescendants().OfType<TaskActionButton>().FirstOrDefault();
                await Assert.That(actionButton).IsNotNull();

                var needsConfirmation = new PreparedTask(1,
                    [new TaskDefinition(1, "Development", "Draft", "", "Context", [], [], [], "main", "r1",
                        [], [], "", ConfirmationItems: [new("Objective missing", "Fill objective", "Objective"),], IsManual: true),],
                    null);
                await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.IsValidationPrimary(needsConfirmation)).IsTrue();
                await Assert.That(DevAgents.Desktop.Services.TaskStatusPresentation.IsValidationPrimary(
                    new PreparedTask(2, [new TaskDefinition(1, "Development", "Ready", "Obj", "Ctx", ["S",], [],
                        [new("AC-1", "Out", "Proof", TaskCriterionKind.Outcome),], "main", "r1", [], [], "Deliv", IsManual: true),], null)))
                    .IsFalse();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task EscapeExitsMarkdownEditingClearsFocusInMainWindowAndStatusPopupUsesHoverButtonsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(
                new DesktopChatFixture(),
                runtime,
                new EngineeringToolsService(new StubPassenger()),
                fixture.Service,
                appearance);
            var mdField = new MarkdownEditableField()
            {
                Text = "Initial **markdown**",
                IsReadOnly = false,
            };
            var mdWindow = new Window()
            {
                Width = 500,
                Height = 200,
                Content = mdField,
            };
            mdWindow.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var previewSurface = mdField.FindControl<Border>("PreviewSurface")!;
                previewSurface.RaiseEvent(new PointerPressedEventArgs(
                    previewSurface,
                    new Pointer(1, PointerType.Mouse, true),
                    mdWindow,
                    new Point(10, 10),
                    0,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonPressed),
                    KeyModifiers.None));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(mdField.IsEditing).IsTrue();

                var editingFinished = false;
                mdField.EditingFinished += (_, _) => editingFinished = true;
                var editorBox = mdField.FindControl<TextBox>("EditorBox")!;
                editorBox.RaiseEvent(new KeyEventArgs()
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Escape,
                    KeyModifiers = KeyModifiers.None,
                    Source = editorBox,
                });
                Dispatcher.UIThread.RunJobs();
                await Assert.That(mdField.IsEditing).IsFalse();
                await Assert.That(editingFinished).IsTrue();
            }
            finally
            {
                mdWindow.Close();
            }

            var window = new MainWindow() { DataContext = model, };
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var searchBox = window.FindControl<TextBox>("NavigationSearchBox")!;
                searchBox.Focus();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(searchBox.IsFocused).IsTrue();

                var escapeArgs = new KeyEventArgs()
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Escape,
                    KeyModifiers = KeyModifiers.None,
                    Source = searchBox,
                };
                searchBox.RaiseEvent(escapeArgs);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(escapeArgs.Handled).IsTrue();
                await Assert.That(searchBox.IsFocused).IsFalse();
                await Assert.That(window.IsVisible).IsTrue();

                var summaryButton = window.FindControl<Button>("TaskStatusSummaryButton")!;
                var flyout = summaryButton.Flyout as WorkspaceFlyout;
                await Assert.That(flyout).IsNotNull();
                await Assert.That(flyout!.Content).IsNotNull();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class StubPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }
}