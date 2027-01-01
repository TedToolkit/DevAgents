// -----------------------------------------------------------------------
// <copyright file="ChatImageAnnotationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

using Material.Icons;
using Material.Icons.Avalonia;

using SkiaSharp;

namespace DevAgents.Tests;

[NotInParallel]
internal sealed class ChatImageAnnotationTests
{
    [Test]
    public async Task ChatInputConvertsSelectionsToOriginalPixelsAsync()
    {
        var image = new PixelSize(1920, 1080);
        var pixels = ChatImageAnnotation.ToPixels(new(320, 180, 128, 90), new(640, 360), image);
        await Assert.That(pixels).IsEqualTo(new PixelRect(960, 540, 384, 270));
        var scaled = ChatImageAnnotation.ToPixels(new(160, 90, 64, 45), new(320, 180), image);
        await Assert.That(scaled).IsEqualTo(pixels);
        var clipped = ChatImageAnnotation.ToPixels(new(-1, -1, 642, 362), new(640, 360), image);
        await Assert.That(clipped).IsEqualTo(new PixelRect(0, 0, 1920, 1080));
    }

    [Test]
    public async Task ChatInputMarksEditsAndSendsOnlyTheSelectedRegionsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            var model = new WorkspaceViewModel(chat, runtime, fixture.Service, appearance, dictation: new NoteSpeech());
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
                await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.Ask).ConfigureAwait(true);
                using var source = SKSurface.Create(new SKImageInfo(1920, 1080));
                source.Canvas.Clear(SKColors.White);
                using var snapshot = source.Snapshot();
                using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100);
                var image = new ChatImage("image/png", png.ToArray());
                var first = new ChatImage("image/png", png.ToArray());
                model.AttachChatImage(first, new RenderTargetBitmap(new PixelSize(64, 36)));
                model.AttachChatImage(image, new RenderTargetBitmap(new PixelSize(64, 36)));
                Dispatcher.UIThread.RunJobs();
                var strip = window.FindControl<ItemsControl>("ChatImageStrip")!;
                var message = ChatMessageItem.FromMessage(new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Reply",
                    Runtime: RuntimeKind.Codex, ModelId: new string('m', 160)));
                window.SetChatEditorExpanded(true);
                await VerifyTitleBarAsync(window, window.FindControl<TextBlock>("ChatEditorTitleBar")!).ConfigureAwait(true);
                window.SetChatEditorExpanded(false);
                var reader = new ChatMessageReaderDialog(message);
                window.ShowChatReader(reader);
                var titleBar = window.FindControl<StackPanel>("ExpandedChatTitleBar")!;
                var collapse = window.FindControl<Button>("CollapseChatViewButton")!;
                await Assert.That(titleBar.Children[0]).IsSameReferenceAs(collapse);
                Dispatcher.UIThread.RunJobs();
                await VerifyTitleBarAsync(window, reader.FindControl<TextBlock>("HeaderTitle")!).ConfigureAwait(true);
                var exitIcon = collapse.GetVisualDescendants().OfType<MaterialIcon>().Single();
                await Assert.That(collapse.Content).IsSameReferenceAs(exitIcon);
                var collapseLabel = AutomationProperties.GetName(collapse);
                await Assert.That(string.IsNullOrWhiteSpace(collapseLabel)).IsFalse();
                await Assert.That(ToolTip.GetTip(collapse)).IsEqualTo($"{collapseLabel} (Esc)");
                await Assert.That(exitIcon.Kind!.Value).IsEqualTo(MaterialIconKind.FullscreenExit);
                var titleHost = window.FindControl<Border>("ChatReaderTitleHost")!;
                await Assert.That(titleHost.Child).IsSameReferenceAs(reader.TitleBar);
                await Assert.That(reader.FindControl<Button>("CopyButton")!.IsEffectivelyVisible).IsTrue();
                await Assert.That(reader.Bounds.Width).IsGreaterThan(880d);
                await Assert.That(titleBar.Bounds.Width).IsLessThan(window.MinWidth - 200);
                var exit = collapse.TranslatePoint(new Rect(collapse.Bounds.Size).Center, window)!.Value;
                window.MouseDown(exit, MouseButton.Left);
                window.MouseUp(exit, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(titleHost.Child).IsNull();
                await Assert.That(window.ActiveOverlay).IsNull();
                await Assert.That(titleBar.IsVisible).IsFalse();
                Click(strip.GetVisualDescendants().OfType<Button>().Last(button => button.Classes.Contains("breadcrumb")));
                await Assert.That(collapse.IsEffectivelyVisible).IsTrue();
                await Assert.That(collapse.TranslatePoint(new Rect(collapse.Bounds.Size).Center, window)).IsEqualTo(exit);
                var viewer = window.FindControl<Grid>("ChatImageViewer")!;
                var tools = window.FindControl<StackPanel>("ChatImageTitleBar")!;
                await Assert.That(tools.IsEffectivelyVisible).IsTrue();
                await window.ChatImageLoad.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                await VerifyTitleBarAsync(window, window.FindControl<TextBlock>("ChatImagePosition")!).ConfigureAwait(true);
                await Assert.That(window.FindControl<StackPanel>("TitleBarNavigation")!.IsVisible).IsFalse();
                await Assert.That(tools.TranslatePoint(default, viewer)!.Value.Y < 0).IsTrue();
                await Assert.That(window.FindControl<Canvas>("ChatImageViewport")!.Bounds.Top).IsLessThan(16d);
                var detail = window.FindControl<Image>("ChatImageDetail")!;
                await Assert.That(detail.Source).IsNotNull();
                await Assert.That(ReferenceEquals(detail.Source, model.ChatImages[1].Preview)).IsFalse();
                await VerifyZoomAndPanAsync(window, model.ChatImages[1]).ConfigureAwait(true);
                Click(window.FindControl<Button>("DrawChatRegionButton")!);
                Press(window, PhysicalKey.Escape);
                await Assert.That(viewer.IsVisible).IsTrue();
                await Assert.That(window.FindControl<Canvas>("ChatDrawingLayer")!.IsVisible).IsFalse();
                Draw(window);
                var choices = window.FindControl<ItemsControl>("ChatNoteChoices")!;
                var layer = window.FindControl<Canvas>("ChatRegionLayer")!;
                await Assert.That(layer).IsNotNull();
                await Assert.That(Frames(layer).Single().Classes.Contains("selected")).IsTrue();
                var label = layer.Children.Single(child => child.Classes.Contains("chatRegionIndex"));
                var frame = Frames(layer).Single();
                await Assert.That(Math.Abs(label.Bounds.Right - frame.Bounds.Right)).IsLessThan(2d);
                await Assert.That(label.Bounds.Bottom <= frame.Bounds.Top).IsTrue();
                var editor = choices.GetVisualDescendants().OfType<TextBox>().Single();
                await Assert.That(editor.MinHeight).IsEqualTo(36d);
                await Assert.That(editor.AcceptsReturn).IsTrue();
                await Assert.That(editor.IsFocused).IsTrue();
                var item = model.ChatImages[1];
                var note = item.Annotations.Single();
                await Assert.That(Math.Abs(note.Bounds.X - 480)).IsLessThan(4);
                await Assert.That(Math.Abs(note.Bounds.Y - 270)).IsLessThan(4);
                await VerifyEditorLayoutAsync(window, editor, note).ConfigureAwait(true);
                editor.Text = "Move";
                editor.CaretIndex = 4;
                Press(window, PhysicalKey.ArrowLeft);
                await Assert.That(editor.CaretIndex).IsEqualTo(3);
                await Assert.That(window.FindControl<TextBlock>("ChatImagePosition")!.Text).IsEqualTo("2 / 2");
                var microphone = choices.GetVisualDescendants().OfType<Button>().Single(x => x.Name == "DictateNoteButton");
                var center = microphone.TranslatePoint(new Point(microphone.Bounds.Width / 2, microphone.Bounds.Height / 2), window)!.Value;
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
                window.MouseMove(new Point(1, 1));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(note.Text).IsEqualTo("Move this button");
                await VerifyRegionEditingAsync(window, layer, note).ConfigureAwait(true);
                var adjusted = note.Bounds;
                await Assert.That(model.Prompt).IsEqualTo("");
                await Assert.That(model.CanSendChat).IsTrue();
                Press(window, PhysicalKey.Escape);
                await Assert.That(viewer.IsVisible).IsTrue();
                await Assert.That(Frames(layer).Single().Classes.Contains("selected")).IsFalse();
                Press(window, PhysicalKey.ArrowLeft);
                await Assert.That(Frames(layer).Length).IsEqualTo(0);
                await Assert.That(window.FindControl<Grid>("ChatNotePanel")!.IsVisible).IsFalse();
                Press(window, PhysicalKey.ArrowRight);
                await Assert.That(Frames(layer).Single().Classes.Contains("selected")).IsFalse();
                Click(choices.GetVisualDescendants().OfType<Button>().Single(x => x.Name == "LocateChatNoteButton"));
                await Assert.That(Frames(layer).Single().Classes.Contains("selected")).IsTrue();
                editor = choices.GetVisualDescendants().OfType<TextBox>().Single();
                await Assert.That(editor.Text).IsEqualTo("Move this button");
                editor.Text = "Move left";
                Draw(window, 0.96, 0.8);
                var extra = item.Annotations.Last();
                choices.GetVisualDescendants().OfType<TextBox>().Single(x => x.DataContext == extra).Text = "Remove me";
                await VerifyLinkedRegionsAsync(window, layer, choices).ConfigureAwait(true);
                await VerifyRegionScrollingAsync(window, layer, choices).ConfigureAwait(true);
                Click(window.FindControl<Button>("PreviousChatNoteButton")!);
                Click(window.FindControl<Button>("PreviousChatNoteButton")!);
                await Assert.That(note.IsSelected).IsTrue();
                Click(window.FindControl<Button>("NextChatNoteButton")!);
                await Assert.That(extra.IsSelected).IsTrue();
                var remove = choices.GetVisualDescendants().OfType<Button>()
                    .Single(x => x.Name == "DeleteChatNoteButton" && x.DataContext == extra);
                await Assert.That(remove.Classes.Contains("annotationRemove")).IsTrue();
                var icon = (MaterialIcon)remove.Content!;
                await Assert.That(icon.Kind!.Value).IsEqualTo(MaterialIconKind.DeleteOutline);
                var color = ((ISolidColorBrush)icon.Foreground!).Color;
                await Assert.That(color.R > color.G && color.R > color.B).IsTrue();
                Click(remove);
                await Assert.That(item.Annotations.Single()).IsSameReferenceAs(note);
                await Assert.That(Frames(layer).Single().DataContext).IsSameReferenceAs(note);
                await Assert.That(Frames(layer).Single().Classes.Contains("selected")).IsFalse();
                await Assert.That(window.FindControl<Button>("PreviewChatNotesButton")).IsNull();
                await Assert.That(window.FindControl<TextBox>("ChatNotesPreview")).IsNull();
                Press(window, PhysicalKey.Escape);
                await Assert.That(viewer.IsVisible).IsFalse();
                await Assert.That(tools.IsVisible).IsFalse();
                await Assert.That(window.FindControl<StackPanel>("TitleBarNavigation")!.IsVisible).IsTrue();
                await Assert.That(model.ChatImages[0].Annotations.Count).IsEqualTo(0);
                var badges = strip.GetVisualDescendants().OfType<Border>().Where(x => x.Classes.Contains("chatNoteCount")).ToArray();
                await Assert.That(badges.Length).IsEqualTo(2);
                await Assert.That(badges[0].IsVisible).IsFalse();
                await Assert.That(badges[1].IsVisible).IsTrue();
                Click(strip.GetVisualDescendants().OfType<Button>().First(button => button.Classes.Contains("breadcrumb")));
                Press(window, PhysicalKey.ArrowRight);
                Press(window, PhysicalKey.Escape);
                await window.ChatImageLoad.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                await Assert.That(detail.Source).IsNull();

                chat.DelayedResult = new();
                chat.DelayedResult.SetException(new InvalidOperationException("Retry"));
                model.Prompt = "Please fix";
                await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.Prompt).IsEqualTo("Please fix");
                await Assert.That(model.ChatImages[1].Annotations.Single().Text).IsEqualTo("Move left");
                chat.DelayedResult = null;
                model.Prompt = "";
                await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(chat.SentText!).Contains("Image 2 (1920 x 1080 px)");
                await Assert.That(chat.SentText!).Contains(
                    $"#1 middle-center [x={adjusted.X}..{adjusted.Right}, y={adjusted.Y}..{adjusted.Bottom}]");
                await Assert.That(chat.SentText!).Contains("Move left");
                await Assert.That(chat.SentText!).DoesNotContain("Remove me");
                await Assert.That(chat.SentText!).DoesNotContain("numbered copy");
                await Assert.That(chat.SentImages!.Count).IsEqualTo(2);
                await Assert.That(chat.SentImages[0]).IsSameReferenceAs(first);
                await Assert.That(chat.SentImages[1]).IsSameReferenceAs(image);
                var displayed = ChatImagePacket.DisplayText(chat.SentText!);
                await Assert.That(displayed).Contains("Move left");
                await Assert.That(displayed).DoesNotContain("[x=");
                await Assert.That(model.HasChatImage).IsFalse();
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
    public async Task DeliveryScreenshotUsesTaskChatAndKeepsAnnotationsOnFailureAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            var model = new WorkspaceViewModel(chat, runtime, fixture.Service, appearance, dictation: new NoteSpeech());
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
                using var source = SKSurface.Create(new SKImageInfo(1920, 1080));
                source.Canvas.Clear(SKColors.White);
                using var snapshot = source.Snapshot();
                using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100);
                var original = png.ToArray();
                var request = Guid.NewGuid();
                var delivery = new TaskDeliveryRecord("feature", fixture.Checkout, TaskDeliveryMode.DirectCommit,
                    DeliveryPhase: "AwaitingApproval", ApprovalRequestId: request, FeedbackImages: [new("image/png", original),]);
                var task = new PreparedTask(7,
                    [new(1, "development", "Test", "Deliver", "Context", [], [], [], "main", "commit", [], [], "Delivery"),],
                    null, Delivery: delivery);
                model.Browser.SelectedTask = new(task, PreparedTaskStatus.Delivering, null);
                var host = new Border();
                await Assert.That(window.ComposeDeliveryFeedback(host, null)).IsTrue();
                window.SetChatEditorExpanded(true);
                await Assert.That(window.FindControl<Border>("FullChatEditor")!.IsVisible).IsTrue();
                window.SetChatEditorExpanded(false);
                var preview = new DeliveryPreviewItem(Guid.NewGuid(), "ui.png", false, null, null, original);
                model.Browser.Delivery.Previews = [preview,];
                await Assert.That(window.ComposeDeliveryFeedback(host, preview)).IsTrue();
                await window.ChatImageLoad.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                await Assert.That(window.FindControl<Grid>("ChatImageViewer")!.IsVisible).IsTrue();
                model.ChatImages.Single().Annotations.Add(new(new(8, 14, 56, 32)) { Text = "Move left", });
                Press(window, PhysicalKey.Escape);
                chat.DelayedResult = new();
                chat.DelayedResult.SetException(new InvalidOperationException("Retry"));
                await Assert.That(model.IsComposingFeedback).IsTrue();
                await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.ChatDiagnostic).IsEqualTo("Retry");
                await Assert.That(model.ChatImages.Single().Annotations.Single().Text).IsEqualTo("Move left");
                var saved = chat.FeedbackId!.Value;
                var refreshed = delivery with
                {
                    FeedbackIds = [saved,],
                    FeedbackImages = [.. delivery.FeedbackImages!, chat.SentImages!.Single(),],
                };
                model.Browser.SelectedTask = new(task with { Delivery = refreshed, }, PreparedTaskStatus.Delivering, null);
                chat.DelayedResult = null;
                await model.AddDeliveryFeedbackCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(chat.FeedbackId).IsEqualTo(saved);
                await Assert.That(chat.SentContext?.TaskId).IsEqualTo(task.Id);
                await Assert.That(chat.FeedbackRequest).IsEqualTo(request);
                await Assert.That(chat.SentMode).IsNull();
                await Assert.That(chat.SentImages!.Single().Content.ToArray()).IsEquivalentTo(original);
                await Assert.That(chat.SentText!).Contains("Image 2 (1920 x 1080 px)");
                await Assert.That(chat.SentText!).Contains("[x=8..64, y=14..46] Move left");
                await Assert.That(model.HasChatImage).IsFalse();

                // A late Enter from an earlier candidate must not send a normal Chat message or amend the new batch.
                model.Browser.SelectedTask = new(task with { Delivery = refreshed, }, PreparedTaskStatus.Delivering, null);
                await Assert.That(model.OpenDeliveryFeedback()).IsTrue();
                model.Prompt = "Check keyboard focus.";
                var next = delivery with { ApprovalRequestId = Guid.NewGuid(), };
                model.Browser.SelectedTask = new(task with { Delivery = next, }, PreparedTaskStatus.Delivering, null);
                await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.IsComposingFeedback).IsTrue();
                await Assert.That(model.Prompt).IsEqualTo("Check keyboard focus.");
                await Assert.That(chat.FeedbackRequest).IsEqualTo(request);
                await Assert.That(chat.SentMode).IsNull();
                await Assert.That(model.OpenDeliveryFeedback()).IsTrue();
                await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(chat.FeedbackRequest).IsEqualTo(next.ApprovalRequestId);
            }
            finally
            {
                window.RequestExplicitExit();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task VerifyTitleBarAsync(MainWindow window, TextBlock title)
    {
        Dispatcher.UIThread.RunJobs();
        window.FinishChatTransition();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        // Hit testing reads the committed scene, which can lag behind layout.
        var compositor = ElementComposition.GetElementVisual(title)!.Compositor;
        await compositor.RequestCommitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
        await Assert.That(window.ExtendClientAreaToDecorationsHint).IsTrue();
        await Assert.That(title.FontWeight).IsEqualTo(FontWeight.Bold);
        await Assert.That(RoleAtCenter(title)).IsEqualTo(WindowDecorationsElementRole.TitleBar);
        var header = window.FindControl<StackPanel>("ExpandedChatTitleBar")!;
        foreach (var button in header.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible))
        {
            await Assert.That(RoleAtCenter(button)).IsEqualTo(WindowDecorationsElementRole.User);
        }

        WindowDecorationsElementRole RoleAtCenter(Control control)
        {
            var center = control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;
            return window.GetVisualAt(center, visual => visual is InputElement { IsHitTestVisible: true, IsEffectivelyVisible: true, })!
                .GetSelfAndVisualAncestors()
                .Select(WindowDecorationProperties.GetElementRole)
                .FirstOrDefault(role => role != WindowDecorationsElementRole.None);
        }
    }

    private static async Task VerifyEditorLayoutAsync(MainWindow window, TextBox editor, ChatImageAnnotation note)
    {
        var field = editor.FindAncestorOfType<MarkdownEditableField>()!;
        var card = editor.GetVisualAncestors().OfType<Border>().First(border => border.Classes.Contains("annotationCard"));
        var mic = field.FindControl<Button>("DictateNoteButton")!;
        await Assert.That(field.FindControl<Button>("FinishNoteButton")).IsNull();
        await Assert.That(mic.IsEffectivelyVisible).IsTrue();
        editor.Text = "Short";
        Dispatcher.UIThread.RunJobs();
        var oneLine = editor.Bounds.Height;
        await Assert.That(oneLine).IsLessThan(50d);
        editor.Text = "First\nSecond\nThird";
        Dispatcher.UIThread.RunJobs();
        await Assert.That(editor.Bounds.Height > oneLine).IsTrue();
        var location = mic.TranslatePoint(default, editor)!.Value;
        await Assert.That(editor.Bounds.Width - location.X - mic.Bounds.Width).IsLessThan(8d);
        await Assert.That(editor.Bounds.Height - location.Y - mic.Bounds.Height).IsLessThan(8d);
        var selected = card.Bounds.Size;
        Press(window, PhysicalKey.Escape);
        await Assert.That(note.IsSelected).IsFalse();
        await Assert.That(mic.IsEffectivelyVisible).IsFalse();
        await Assert.That(card.Bounds.Size).IsEqualTo(selected);
        editor.Focus();
        Dispatcher.UIThread.RunJobs();
        await Assert.That(mic.IsEffectivelyVisible).IsTrue();
        await Assert.That(card.Bounds.Size).IsEqualTo(selected);
        var center = mic.TranslatePoint(new Rect(mic.Bounds.Size).Center, window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        window.MouseMove(new Point(1, 1));
        Dispatcher.UIThread.RunJobs();
        await Assert.That(note.IsSelected).IsTrue();
        await Assert.That(note.Text).IsEqualTo("First\nSecond\nThird this button");
        editor.Text = new('W', 1000);
        Dispatcher.UIThread.RunJobs();
        await Assert.That(editor.Bounds.Height).IsEqualTo(160d);
        editor.Text = "Short";
        Dispatcher.UIThread.RunJobs();
        await Assert.That(editor.Bounds.Height).IsEqualTo(oneLine);
    }

    private static async Task VerifyZoomAndPanAsync(MainWindow window, ChatImageItem item)
    {
        var surface = window.FindControl<Grid>("ChatImageSurface")!;
        var fit = surface.Bounds;
        var anchor = surface.TranslatePoint(new Point(fit.Width * 0.4, fit.Height / 2), window)!.Value;
        window.MouseWheel(anchor, new Vector(0, 5), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var zoomed = surface.Bounds;
        await Assert.That(zoomed.Width > fit.Width * 2).IsTrue();
        var local = window.TranslatePoint(anchor, surface)!.Value;
        await Assert.That(Math.Abs((local.X / zoomed.Width) - 0.4)).IsLessThan(0.002);
        var draw = window.FindControl<Button>("DrawChatRegionButton")!;
        var tool = draw.TranslatePoint(new Rect(draw.Bounds.Size).Center, window)!.Value;
        window.MouseDown(tool, MouseButton.Left);
        window.MouseUp(tool, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        await Assert.That(window.FindControl<Canvas>("ChatDrawingLayer")!.IsVisible).IsTrue();
        await Assert.That(surface.Bounds).IsEqualTo(zoomed);
        var end = new Point(anchor.X + 40, anchor.Y - 25);
        window.MouseDown(anchor, MouseButton.Middle);
        window.MouseMove(end, RawInputModifiers.MiddleMouseButton);
        window.MouseUp(end, MouseButton.Middle);
        Dispatcher.UIThread.RunJobs();
        await Assert.That(surface.Bounds.X - zoomed.X).IsEqualTo(40d);
        await Assert.That(surface.Bounds.Y - zoomed.Y).IsEqualTo(-25d);
        await Assert.That(item.Annotations.Count).IsEqualTo(0);
        var corner = surface.TranslatePoint(new Point(zoomed.Width * 0.45, zoomed.Height * 0.6), window)!.Value;
        window.MouseDown(end, MouseButton.Left);
        window.MouseMove(corner, RawInputModifiers.LeftMouseButton);
        window.MouseUp(corner, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        var note = item.Annotations.Single();
        await Assert.That(Math.Abs(note.Bounds.X - 768)).IsLessThan(3);
        await Assert.That(Math.Abs(note.Bounds.Y - 540)).IsLessThan(3);
        await Assert.That(Math.Abs(note.Bounds.Right - 864)).IsLessThan(3);
        await Assert.That(Math.Abs(note.Bounds.Bottom - 648)).IsLessThan(3);
        await Assert.That(note.IsSelected).IsTrue();
        var original = note.Bounds;
        Click(window.FindControl<Button>("FitChatImageButton")!);
        var blank = surface.TranslatePoint(new Point(10, 10), window)!.Value;
        window.MouseDown(blank, MouseButton.Left);
        window.MouseUp(blank, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        await Assert.That(note.IsSelected).IsFalse();
        await Assert.That(note.Bounds).IsEqualTo(original);
        await Assert.That(surface.IsEffectivelyVisible).IsTrue();
        var remove = window.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "DeleteChatNoteButton");
        await Assert.That(remove.IsVisible).IsFalse();
        Click(remove);
        await Assert.That(item.Annotations.Single()).IsSameReferenceAs(note);
        var card = remove.GetVisualAncestors().OfType<Border>().First(border => border.Classes.Contains("annotationCard"));
        var padding = card.TranslatePoint(new Point(card.Bounds.Width - 5, 12), window)!.Value;
        window.MouseDown(padding, MouseButton.Left);
        window.MouseUp(padding, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        await Assert.That(note.IsSelected).IsTrue();
        await Assert.That(remove.IsEffectivelyVisible).IsTrue();
        Click(remove);
        await Assert.That(surface.Bounds).IsEqualTo(fit);
    }

    private static async Task VerifyRegionEditingAsync(MainWindow window, Canvas layer, ChatImageAnnotation note)
    {
        var original = note.Bounds;
        Drag(window, Frames(layer).Single(), 26, 16);
        await Assert.That(note.Bounds.X > original.X && note.Bounds.Y > original.Y).IsTrue();
        await Assert.That(note.Bounds.Size).IsEqualTo(original.Size);
        var moved = note.Bounds;
        Drag(window, Frames(layer).Single(), -3000, -3000);
        await Assert.That(note.Bounds.X).IsEqualTo(0);
        await Assert.That(note.Bounds.Y).IsEqualTo(0);
        await Assert.That(note.Bounds.Size).IsEqualTo(original.Size);
        Drag(window, Frames(layer).Single(), moved.X * layer.Bounds.Width / 1920, moved.Y * layer.Bounds.Height / 1080);
        await Assert.That(note.Bounds).IsEqualTo(moved);

        var handles = window.FindControl<Grid>("ChatResizeHandles")!;
        await Assert.That(handles.IsEffectivelyVisible).IsTrue();
        await Assert.That(handles.Children.Count).IsEqualTo(8);
        foreach (var handle in handles.Children)
        {
            var before = note.Bounds;
            Drag(window, handle, 6, 5);
            var after = note.Bounds;
            await Assert.That(after.X > before.X).IsEqualTo(handle.HorizontalAlignment == HorizontalAlignment.Left);
            await Assert.That(after.Right > before.Right).IsEqualTo(handle.HorizontalAlignment == HorizontalAlignment.Right);
            await Assert.That(after.Y > before.Y).IsEqualTo(handle.VerticalAlignment == VerticalAlignment.Top);
            await Assert.That(after.Bottom > before.Bottom).IsEqualTo(handle.VerticalAlignment == VerticalAlignment.Bottom);
        }

        var corner = window.FindControl<Border>("ChatBottomRightHandle")!;
        var initial = note.Bounds;
        Drag(window, corner, -3000, -3000, cancel: true);
        await Assert.That(note.Bounds).IsEqualTo(initial);
        await Assert.That(note.Text).IsEqualTo("Move this button");
        await Assert.That(note.Number).IsEqualTo(1);
        await Assert.That(note.IsSelected).IsTrue();
        Drag(window, corner, -24, -20);
        await Assert.That(note.Bounds.Width < initial.Width && note.Bounds.Height < initial.Height).IsTrue();
        await Assert.That(note.Dimensions).IsEqualTo($"{note.Bounds.Width} × {note.Bounds.Height} px");
        await Assert.That(Frames(layer).Single().DataContext).IsSameReferenceAs(note);
    }

    private static void Drag(MainWindow window, Control control, double dx, double dy, bool cancel = false)
    {
        var start = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        var end = new Point(start.X + dx, start.Y + dy);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        if (cancel)
        {
            Press(window, PhysicalKey.Escape);
        }

        window.MouseUp(end, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static Border[] Frames(Canvas layer)
    {
        return layer.Children.OfType<Border>().Where(control => control.Classes.Contains("chatRegion")).ToArray();
    }

    private static async Task VerifyLinkedRegionsAsync(MainWindow window, Canvas layer, ItemsControl choices)
    {
        Press(window, PhysicalKey.Escape);
        var frames = Frames(layer);
        await Assert.That(frames.Length).IsEqualTo(2);
        await Assert.That(frames.All(frame => frame.IsEffectivelyVisible && !frame.Classes.Contains("selected"))).IsTrue();
        var first = frames.Single(frame => frame.DataContext is ChatImageAnnotation { Number: 1, });
        var second = frames.Single(frame => frame.DataContext is ChatImageAnnotation { Number: 2, });
        var normal = first.BorderBrush;
        await Assert.That(first.TryFindResource("AnnotationQuoteBorderBrush", first.ActualThemeVariant, out var quote)).IsTrue();
        await Assert.That(ReferenceEquals(normal, quote)).IsTrue();
        var point = first.TranslatePoint(new Point(first.Bounds.Width / 2, first.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        await Assert.That(first.Classes.Contains("selected")).IsTrue();
        await Assert.That(Equals(first.BorderBrush, normal)).IsFalse();
        await Assert.That(first.TryFindResource("LinkBrush", first.ActualThemeVariant, out var selection)).IsTrue();
        await Assert.That(ReferenceEquals(first.BorderBrush, selection)).IsTrue();
        await Assert.That(first.TryFindResource("TextSelectionBrush", first.ActualThemeVariant, out var textSelection)).IsTrue();
        await Assert.That(ReferenceEquals(((Border)first.Child!).Background, textSelection)).IsTrue();
        await Assert.That(first.BorderThickness.Left > second.BorderThickness.Left).IsTrue();
        var editor = choices.GetVisualDescendants().OfType<TextBox>().Single(x => x.DataContext == first.DataContext);
        await Assert.That(editor.IsFocused).IsTrue();
        Click(choices.GetVisualDescendants().OfType<Button>()
            .Single(x => x.Name == "LocateChatNoteButton" && x.DataContext == second.DataContext));
        await Assert.That(first.Classes.Contains("selected")).IsFalse();
        await Assert.That(second.Classes.Contains("selected")).IsTrue();
        await Assert.That(Frames(layer).Length).IsEqualTo(2);
    }

    private static async Task VerifyRegionScrollingAsync(MainWindow window, Canvas layer, ItemsControl choices)
    {
        for (var i = 0; i < 7; i++)
        {
            var start = 0.02 + (i * 0.1);
            Draw(window, start, start + 0.05);
        }

        var scroll = choices.FindAncestorOfType<ScrollViewer>()!;
        await Assert.That(scroll.Extent.Height > scroll.Viewport.Height).IsTrue();
        foreach (var number in new[] { 1, 9, })
        {
            var badge = layer.Children.OfType<Border>().Single(x => x.Classes.Contains("chatRegionIndex")
                && x.DataContext is ChatImageAnnotation note && note.Number == number);
            var point = badge.TranslatePoint(new Point(10, 10), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var editor = choices.GetVisualDescendants().OfType<TextBox>().Single(x => x.DataContext == badge.DataContext);
            await Assert.That(editor.IsFocused).IsTrue();
            var position = editor.TranslatePoint(default, scroll)!.Value;
            await Assert.That(position.Y >= 0 && position.Y + editor.Bounds.Height <= scroll.Bounds.Height).IsTrue();
        }

        for (var i = 9; i > 2; i--)
        {
            Click(choices.GetVisualDescendants().OfType<Button>().Single(x => x.Name == "LocateChatNoteButton"
                && x.DataContext is ChatImageAnnotation note && note.Number == i));
            var remove = choices.GetVisualDescendants().OfType<Button>().Single(x => x.Name == "DeleteChatNoteButton"
                && x.DataContext is ChatImageAnnotation note && note.Number == i);
            Click(remove);
        }

        await Assert.That(Frames(layer).Length).IsEqualTo(2);
    }

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(MainWindow window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Draw(MainWindow window, double from = 0.75, double to = 0.25)
    {
        Click(window.FindControl<Button>("DrawChatRegionButton")!);
        var canvas = window.FindControl<Canvas>("ChatDrawingLayer")!;
        var start = canvas.TranslatePoint(new Point(canvas.Bounds.Width * from, canvas.Bounds.Height * from), window)!.Value;
        var end = canvas.TranslatePoint(new Point(canvas.Bounds.Width * to, canvas.Bounds.Height * to), window)!.Value;
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    internal sealed class NoteSpeech : IChatDictationService
    {
        public Task<string> DictateAsync(Task stop, IProgress<int> audioLevel, CancellationToken cancellationToken)
        {
            return Task.FromResult("this button");
        }
    }
}