// -----------------------------------------------------------------------
// <copyright file="ChatImageTransferTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

[NotInParallel]
internal sealed class ChatImageTransferTests
{
    [Test]
    public async Task SharedChatElementMatchesBothEndpointsAndCropsWithoutStretchingAsync()
    {
        var full = new Rect(48, 48, 1200, 800);
        var thumbnail = new Rect(880, 560, 64, 64);
        await Assert.That(ChatViewTransition.Interpolate(thumbnail, full, 0)).IsEqualTo(thumbnail);
        await Assert.That(ChatViewTransition.Interpolate(thumbnail, full, 1)).IsEqualTo(full);
        var middle = ChatViewTransition.Interpolate(thumbnail, full, 0.5);
        await Assert.That(middle).IsEqualTo(new Rect(464, 304, 632, 432));
        await Assert.That(ChatViewTransition.Cover(full, thumbnail.Size)).IsEqualTo(new Rect(248, 48, 800, 800));
        await Assert.That(ChatViewTransition.Cover(full, full.Size)).IsEqualTo(full);
    }

    [Test]
    public async Task HeaderFadeRestoresTheTitleWhenInterruptedAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var fade = new HeaderFade();
            var title = new TextBlock();
            var actions = new StackPanel();
            fade.Begin(title, actions);
            await Assert.That(title.Opacity).IsEqualTo(0d);
            fade.Advance(0.5);
            await Assert.That(title.Opacity).IsGreaterThan(0d);
            await Assert.That(title.Opacity).IsLessThan(1d);
            await Assert.That(actions.Opacity).IsEqualTo(title.Opacity);
            var next = new TextBlock();
            fade.Begin(next, actions);
            await Assert.That(title.Opacity).IsEqualTo(1d);
            await Assert.That(next.Opacity).IsEqualTo(0d);
            fade.Finish();
            await Assert.That(next.Opacity).IsEqualTo(1d);
            await Assert.That(actions.Opacity).IsEqualTo(1d);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ReaderReturnsToTheSameMessageAfterTheListRefreshesAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var context = new ChatContext(fixture.Service.State.Projects.Single().Registration.ProjectStateId, project);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            var model = new WorkspaceViewModel(chat, runtime, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
                await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.Ask).ConfigureAwait(true);
                var messages = Enumerable.Range(0, 7).Select(i => new ChatMessage(
                    Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", $"Message {i} " + new string('a', 550))).ToArray();
                chat.Decision = new(Guid.NewGuid(), 1, context, ChatDecisionKind.PublishIssue, ChatDecisionState.Pending,
                    "Review", "Pending proposal");
                chat.Messages = messages;
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.VisibleChatMessages.Count).IsEqualTo(messages.Length);
                Dispatcher.UIThread.RunJobs();
                var scroll = window.FindControl<ScrollViewer>("ChatPanelScroll")!;
                scroll.ScrollToHome();
                Dispatcher.UIThread.RunJobs();
                Button ExpandButton()
                {
                    return scroll.GetVisualDescendants().OfType<Button>().First(button => button.Name == "ExpandChatMessageButton");
                }

                var original = ExpandButton();
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(ExpandButton()).IsSameReferenceAs(original);
                var language = appearance.State.ResolvedCulture.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
                    ? AppearanceLanguage.English : AppearanceLanguage.SimplifiedChinese;
                var previous = model.VisibleChatMessages[0].ExpandButtonText;
                await appearance.SetPreferenceAsync(new(language), CancellationToken.None).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                var first = ExpandButton();
                var localized = model.VisibleChatMessages[0].ExpandButtonText;
                await Assert.That(localized).IsNotEqualTo(previous);
                await Assert.That(first.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == localized)).IsTrue();
                scroll.ScrollToHome();
                Dispatcher.UIThread.RunJobs();
                first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(window.ActiveOverlay).IsNotNull();
                chat.Messages = messages.Reverse().ToArray();
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                PressKey(window, PhysicalKey.Escape);
                var card = scroll.GetVisualDescendants().OfType<Border>().Single(border => border.Classes.Contains("chatAgentCard")
                    && border.DataContext is ChatMessageItem item && item.Message.Id == messages[0].Id);
                var layer = window.FindControl<ChatViewTransition>("ChatTransitionLayer")!;
                var root = window.FindControl<Grid>("ChatMotionRoot")!;
                var landing = card.TranslatePoint(new Rect(card.Bounds.Size).Center, root)!.Value;
                await Assert.That(layer.Origin.Contains(landing)).IsTrue();
                await Assert.That(scroll.Offset.Y).IsGreaterThan(0d);
                var center = card.TranslatePoint(new Rect(card.Bounds.Size).Center, scroll)!.Value;
                await Assert.That(new Rect(scroll.Bounds.Size).Contains(center)).IsTrue();
                window.FinishChatTransition();
                await Assert.That(window.FindControl<StackPanel>("TitleBarNavigation")!.Opacity).IsEqualTo(1d);
                await Assert.That(window.FindControl<StackPanel>("TitleBarActions")!.Opacity).IsEqualTo(1d);
                const string ownerText = "First line\n原始消息 **text**";
                chat.Messages = [new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", ownerText),];
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                var copy = scroll.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "CopyOwnerMessageButton");
                copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(await window.Clipboard!.TryGetTextAsync().ConfigureAwait(true)).IsEqualTo(ownerText);
                await model.Browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
            }
            finally
            {
                window.RequestExplicitExit();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ChatInputReceivesClipboardAndDroppedImagesAndRemovesOnlySelectedThumbnailAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
                await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.Ask).ConfigureAwait(true);
                var box = window.FindControl<TextBox>("ChatPromptBox")!;
                model.Prompt = "Compare screenshots";
                box.Focus();
                var iconUri = new Uri("avares://DevAgents.Desktop/Assets/icon.png");
                var filePath = Path.Combine(fixture.Root, "test-image.png");
                var stream = Avalonia.Platform.AssetLoader.Open(iconUri);
                await using var source = stream.ConfigureAwait(true);
                var output = File.Create(filePath);
                await using (output.ConfigureAwait(true))
                {
                    await stream.CopyToAsync(output).ConfigureAwait(true);
                }

                var file = await window.StorageProvider.TryGetFileFromPathAsync(filePath).ConfigureAwait(true);
                await Assert.That(file).IsNotNull();
                await window.Clipboard!.SetFilesAsync([file!,]).ConfigureAwait(true);
                window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
                window.KeyReleaseQwerty(PhysicalKey.V, RawInputModifiers.Control);
                await WaitForImportAsync(model).ConfigureAwait(true);
                await Assert.That(model.ChatImages.Count).IsEqualTo(1);
                var first = model.ChatImages[0];
                await Assert.That(first.Image.MediaType).IsEqualTo("image/png");

                using var drop = new DataTransfer();
                var second = await window.StorageProvider.TryGetFileFromPathAsync(filePath).ConfigureAwait(true);
                drop.Add(DataTransferItem.CreateFile(second));
                var dropped = new DragEventArgs(DragDrop.DropEvent, drop, box, default, KeyModifiers.None);
                box.RaiseEvent(dropped);
                await WaitForImportAsync(model).ConfigureAwait(true);
                await Assert.That(dropped.Handled).IsTrue();
                await Assert.That(model.ChatImages.Count).IsEqualTo(2);
                await Assert.That(model.Prompt).IsEqualTo("Compare screenshots");
                window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control);
                window.KeyReleaseQwerty(PhysicalKey.V, RawInputModifiers.Control);
                await WaitForImportAsync(model).ConfigureAwait(true);
                await Assert.That(model.ChatImages.Count).IsEqualTo(3);
                await VerifyImageNavigationAsync(window).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                var strip = window.FindControl<ItemsControl>("ChatImageStrip")!;
                var remove = strip.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.Classes.Contains("removeChatImage")).ToArray();
                await Assert.That(remove.Length).IsEqualTo(3);
                remove[2].Command!.Execute(remove[2].CommandParameter);
                remove[1].Command!.Execute(remove[1].CommandParameter);
                await Assert.That(model.ChatImages.Single()).IsSameReferenceAs(first);
                var preview = strip.GetVisualDescendants().OfType<Button>().First(button => button.Classes.Contains("breadcrumb"));
                preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var viewer = window.FindControl<Grid>("ChatImageViewer")!;
                await Assert.That(viewer.IsVisible).IsTrue();
                var detail = window.FindControl<Image>("ChatImageDetail")!;
                await Assert.That(detail.Source).IsNotNull();
                await Assert.That(window.FindControl<Grid>("ChatImageNavigation")!.IsVisible).IsFalse();
                await window.ChatImageLoad.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                var onlyImage = detail.Source;
                PressKey(window, PhysicalKey.ArrowRight);
                await Assert.That(detail.Source).IsSameReferenceAs(onlyImage);
                Dispatcher.UIThread.RunJobs();
                window.FinishChatTransition();
                var point = detail.TranslatePoint(new Point(detail.Bounds.Width / 2, detail.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(viewer.IsVisible).IsFalse();
                await Assert.That(detail.Source).IsNull();
                await Assert.That(model.ChatImages.Single()).IsSameReferenceAs(first);
                await Assert.That(model.Prompt).IsEqualTo("Compare screenshots");

                preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(viewer.IsVisible).IsTrue();
                window.FindControl<Button>("CollapseChatViewButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(viewer.IsVisible).IsFalse();
                await Assert.That(model.ChatImages.Single()).IsSameReferenceAs(first);
            }
            finally
            {
                window.RequestExplicitExit();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task VerifyImageNavigationAsync(MainWindow window)
    {
        window.SetChatEditorExpanded(true);
        Dispatcher.UIThread.RunJobs();
        var header = window.FindControl<TextBlock>("ChatEditorTitleBar")!;
        var collapse = window.FindControl<Button>("CollapseChatViewButton")!;
        var tools = window.FindControl<StackPanel>("ChatImageTitleBar")!;
        await Assert.That(header.IsEffectivelyVisible && collapse.IsEffectivelyVisible).IsTrue();
        await Assert.That(tools.IsVisible).IsFalse();
        var layer = window.FindControl<ChatViewTransition>("ChatTransitionLayer")!;
        await Assert.That(layer.Origin.Width).IsGreaterThan(0d);
        await Assert.That(layer.Destination.Width).IsGreaterThan(layer.Origin.Width);
        var exit = collapse.TranslatePoint(new Rect(collapse.Bounds.Size).Center, window)!.Value;
        var strip = window.FindControl<ItemsControl>("ChatImageStrip")!;
        var previews = strip.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("breadcrumb")).ToArray();
        previews[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var viewer = window.FindControl<Grid>("ChatImageViewer")!;
        var editor = window.FindControl<Border>("FullChatEditor")!;
        var detail = window.FindControl<Image>("ChatImageDetail")!;
        await Assert.That(header.IsVisible).IsFalse();
        await Assert.That(tools.IsVisible).IsTrue();
        var root = window.FindControl<Grid>("ChatMotionRoot")!;
        var secondCenter = previews[1].TranslatePoint(new Rect(previews[1].Bounds.Size).Center, root)!.Value;
        await Assert.That(layer.Origin.Center).IsEqualTo(secondCenter);
        await Assert.That(layer.Destination.Width).IsGreaterThan(layer.Origin.Width);
        await Assert.That(collapse.Opacity).IsEqualTo(1d);
        await Assert.That(layer.Expanded).IsNull();
        var second = detail.Source;
        await Assert.That(second).IsNotNull();
        PressKey(window, PhysicalKey.ArrowRight);
        await Assert.That(ReferenceEquals(second, detail.Source)).IsFalse();
        var position = window.FindControl<TextBlock>("ChatImagePosition")!;
        await Assert.That(position.Text).IsEqualTo("3 / 3");
        PressKey(window, PhysicalKey.ArrowRight);
        await Assert.That(position.Text).IsEqualTo("1 / 3");
        PressKey(window, PhysicalKey.ArrowLeft);
        await Assert.That(position.Text).IsEqualTo("3 / 3");
        window.FindControl<Button>("PreviousChatImageButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Assert.That(position.Text).IsEqualTo("2 / 3");
        window.FindControl<Button>("NextChatImageButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Assert.That(position.Text).IsEqualTo("3 / 3");

        PressKey(window, PhysicalKey.Escape);
        await Assert.That(layer.Compact).IsNull();
        await window.ChatImageLoad.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await Assert.That(detail.Source).IsNull();
        var thirdCenter = previews[2].TranslatePoint(new Rect(previews[2].Bounds.Size).Center, root)!.Value;
        await Assert.That(layer.Origin.Center).IsEqualTo(thirdCenter);
        await Assert.That(viewer.IsVisible).IsFalse();
        await Assert.That(editor.IsVisible && editor.IsEnabled).IsTrue();
        await Assert.That(header.IsEffectivelyVisible).IsTrue();
        await Assert.That(tools.IsVisible).IsFalse();
        await Assert.That(collapse.TranslatePoint(new Rect(collapse.Bounds.Size).Center, window)).IsEqualTo(exit);
        await Assert.That(window.FindControl<SplitView>("NavigationSplitView")!.IsVisible).IsFalse();
        window.MouseDown(exit, MouseButton.Left);
        window.MouseUp(exit, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        await Assert.That(editor.IsVisible).IsFalse();
        window.FinishChatTransition();
        await Assert.That(layer.Compact).IsNull();
        await Assert.That(layer.Expanded).IsNull();
        await Assert.That(viewer.RenderTransform).IsNull();
        await Assert.That(editor.RenderTransform).IsNull();
        await Assert.That(collapse.IsEffectivelyVisible).IsFalse();
        await Assert.That(window.FindControl<TextBox>("ChatPromptBox")!.IsFocused).IsTrue();
        await Assert.That(window.FindControl<SplitView>("NavigationSplitView")!.IsVisible).IsTrue();
    }

    private static void PressKey(MainWindow window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task WaitForImportAsync(WorkspaceViewModel model)
    {
        Dispatcher.UIThread.RunJobs();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (model.IsAddingChatImages)
        {
            await Task.Delay(10, timeout.Token).ConfigureAwait(true);
        }
    }
}