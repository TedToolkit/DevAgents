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
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

[NotInParallel]
internal sealed class ChatImageTransferTests
{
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
                window.SetChatEditorExpanded(true);
                Dispatcher.UIThread.RunJobs();
                window.SetChatEditorExpanded(false);
                Dispatcher.UIThread.RunJobs();
                var strip = window.FindControl<ItemsControl>("ChatImageStrip")!;
                var remove = strip.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.Classes.Contains("removeChatImage")).ToArray();
                await Assert.That(remove.Length).IsEqualTo(2);
                remove[1].Command!.Execute(remove[1].CommandParameter);
                await Assert.That(model.ChatImages.Single()).IsSameReferenceAs(first);
                var preview = strip.GetVisualDescendants().OfType<Button>().First(button => button.Classes.Contains("breadcrumb"));
                preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var viewer = window.FindControl<Grid>("ChatImageViewer")!;
                await Assert.That(viewer.IsVisible).IsTrue();
                var detail = window.FindControl<Image>("ChatImageDetail")!;
                await Assert.That(detail.Source).IsNotNull();
                Dispatcher.UIThread.RunJobs();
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
                window.FindControl<Button>("CloseChatImageButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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