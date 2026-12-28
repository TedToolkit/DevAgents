// -----------------------------------------------------------------------
// <copyright file="ChatImageAnnotationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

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
                model.AttachChatImage(image, new RenderTargetBitmap(new PixelSize(64, 36)));
                model.AttachChatImage(image, new RenderTargetBitmap(new PixelSize(64, 36)));
                Dispatcher.UIThread.RunJobs();
                var strip = window.FindControl<ItemsControl>("ChatImageStrip")!;
                var preview = strip.GetVisualDescendants().OfType<Button>().Last(button => button.Classes.Contains("breadcrumb"));
                Click(preview);
                var viewer = window.FindControl<Grid>("ChatImageViewer")!;
                Click(window.FindControl<Button>("DrawChatRegionButton")!);
                Press(window, PhysicalKey.Escape);
                await Assert.That(viewer.IsVisible).IsTrue();
                await Assert.That(window.FindControl<Canvas>("ChatDrawingLayer")!.IsVisible).IsFalse();
                Draw(window);
                var editor = window.FindControl<TextBox>("ChatNoteText")!;
                await Assert.That(editor.IsFocused).IsTrue();
                var item = model.ChatImages[1];
                var note = item.Annotations.Single();
                await Assert.That(Math.Abs(note.Bounds.X - 480)).IsLessThan(4);
                await Assert.That(Math.Abs(note.Bounds.Y - 270)).IsLessThan(4);
                editor.Text = "Move";
                editor.CaretIndex = 4;
                Press(window, PhysicalKey.ArrowLeft);
                await Assert.That(editor.CaretIndex).IsEqualTo(3);
                await Assert.That(window.FindControl<TextBlock>("ChatImagePosition")!.Text).IsEqualTo("2 / 2");
                var microphone = window.FindControl<Button>("DictateNoteButton")!;
                var center = microphone.TranslatePoint(new Point(microphone.Bounds.Width / 2, microphone.Bounds.Height / 2), window)!.Value;
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(note.Text).IsEqualTo("Move this button");
                await Assert.That(model.Prompt).IsEqualTo("");
                await Assert.That(model.CanSendChat).IsTrue();
                Press(window, PhysicalKey.Escape);
                await Assert.That(viewer.IsVisible).IsTrue();
                Press(window, PhysicalKey.ArrowLeft);
                await Assert.That(window.FindControl<Grid>("ChatNotePanel")!.IsVisible).IsFalse();
                Press(window, PhysicalKey.ArrowRight);
                var choices = window.FindControl<StackPanel>("ChatNoteChoices")!;
                Click(choices.Children.OfType<Button>().Single());
                await Assert.That(editor.Text).IsEqualTo("Move this button");
                editor.Text = "Move left";
                Draw(window);
                editor.Text = "Remove me";
                Click(window.FindControl<Button>("DeleteChatNoteButton")!);
                await Assert.That(item.Annotations.Single()).IsSameReferenceAs(note);
                Click(window.FindControl<Button>("PreviewChatNotesButton")!);
                var instructions = window.FindControl<TextBox>("ChatNotesPreview")!.Text!;
                await Assert.That(instructions).Contains("Image 2 (1920 x 1080 px), numbered copy in attachment 3");
                await Assert.That(instructions).Contains("#1 middle-center [x=");
                await Assert.That(instructions).Contains("Move left");
                await Assert.That(instructions).DoesNotContain("Remove me");
                Press(window, PhysicalKey.Escape);
                await Assert.That(viewer.IsVisible).IsTrue();
                Press(window, PhysicalKey.Escape);
                await Assert.That(viewer.IsVisible).IsFalse();
                await Assert.That(model.ChatImages[0].Annotations.Count).IsEqualTo(0);
                var badges = strip.GetVisualDescendants().OfType<Border>().Where(x => x.Classes.Contains("chatNoteCount")).ToArray();
                await Assert.That(badges.Length).IsEqualTo(2);
                await Assert.That(badges[0].IsVisible).IsFalse();
                await Assert.That(badges[1].IsVisible).IsTrue();

                chat.DelayedResult = new();
                chat.DelayedResult.SetException(new InvalidOperationException("Retry"));
                model.Prompt = "Please fix";
                await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.Prompt).IsEqualTo("Please fix");
                await Assert.That(model.ChatImages[1].Annotations.Single().Text).IsEqualTo("Move left");
                chat.DelayedResult = null;
                model.Prompt = "";
                await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(chat.SentText).IsEqualTo(instructions);
                await Assert.That(chat.SentImages!.Count).IsEqualTo(3);
                await Assert.That(chat.SentImages[0]).IsSameReferenceAs(image);
                await Assert.That(chat.SentImages[1]).IsSameReferenceAs(image);
                using var map = SKBitmap.Decode(chat.SentImages[2].Content.Span);
                await Assert.That(map.Width).IsEqualTo(1500);
                var edge = map.GetPixel((int)(note.Bounds.X * 1500d / 1920), map.Height / 2);
                await Assert.That(edge.Red > edge.Green).IsTrue();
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

    private static void Draw(MainWindow window)
    {
        Click(window.FindControl<Button>("DrawChatRegionButton")!);
        var canvas = window.FindControl<Canvas>("ChatDrawingLayer")!;
        var start = canvas.TranslatePoint(new Point(canvas.Bounds.Width * 0.75, canvas.Bounds.Height * 0.75), window)!.Value;
        var end = canvas.TranslatePoint(new Point(canvas.Bounds.Width * 0.25, canvas.Bounds.Height * 0.25), window)!.Value;
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class NoteSpeech : IChatDictationService
    {
        public Task<string> DictateAsync(Task stop, IProgress<int> audioLevel, CancellationToken cancellationToken)
        {
            return Task.FromResult("this button");
        }
    }
}