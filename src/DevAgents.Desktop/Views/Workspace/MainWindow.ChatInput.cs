// -----------------------------------------------------------------------
// <copyright file="MainWindow.ChatInput.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
    private ChatImageItem? _previewedChatImage;

    private Bitmap? _decodedChatImage;

    private Border? _feedbackHost;

    internal Task ChatImageLoad { get; private set; } = Task.CompletedTask;

    internal Task<bool> OpenPreviewFeedbackAsync(AgentActivityTarget target, Guid bundle, Guid request)
    {
        return Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (_closing || DataContext is not WorkspaceViewModel model
                || !await model.Browser.NavigateToActivityTargetAsync(target).ConfigureAwait(true)
                || _closing || DataContext != model
                || model.Browser.SelectedProject?.Registration.ProjectStateId != target.ProjectStateId
                || model.Browser.SelectedTask?.Task.Id != target.ObjectId
                || model.Browser.SelectedTaskDelivery is not { } delivery
                || delivery.Artifacts?.BundleId != bundle || delivery.ApprovalRequestId != request)
            {
                return false;
            }

            RestoreFromTray();
            model.Browser.TaskDetailTab = 5;
            model.Browser.Delivery.SelectSummaryModeCommand.Execute(null);
            return await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var view = this.GetVisualDescendants().OfType<TaskDeliveryView>().FirstOrDefault(item => item.IsEffectivelyVisible);
                return view is not null && view.DataContext == model.Browser
                    && model.Browser.SelectedTaskDelivery?.ApprovalRequestId == request
                    && model.Browser.SelectedTaskDelivery?.Artifacts?.BundleId == bundle
                    && ComposeDeliveryFeedback(view.FeedbackHost, null);
            }, DispatcherPriority.Loaded);
        });
    }

    internal bool ComposeDeliveryFeedback(Border host, DeliveryPreviewItem? screenshot)
    {
        if (DataContext is not WorkspaceViewModel model
            || (screenshot is not null && !model.Browser.Delivery.Previews.Contains(screenshot))
            || !model.OpenDeliveryFeedback())
        {
            return false;
        }

        SetChatEditorExpanded(false);
        if (_feedbackHost != host)
        {
            RestoreChatComposer();
            _feedbackHost = host;
            host.DataContext = model;
            InlineChatHost.Child = null;
            host.Child = ChatComposer;
            host.IsVisible = true;
            host.DetachedFromVisualTree += FeedbackHostDetached;
        }

        ChatPromptBox.Focus();
        if (screenshot is null)
        {
            return true;
        }

        try
        {
            var type = screenshot.Path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
            AttachImage(model, new ChatImage(type, screenshot.Original));
            ShowChatImage(model.ChatImages[^1]);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            model.ChatDiagnostic = Localization.Chat.InvalidImage;
        }

        return true;
    }

    private void FeedbackHostDetached(object? sender, VisualTreeAttachmentEventArgs args)
    {
        RestoreChatComposer();
        if (DataContext is not WorkspaceViewModel model || model.HasFeedbackDraft)
        {
            return;
        }

        model.ExitFeedbackCommand.Execute(null);
    }

    private void RestoreChatComposer()
    {
        if (_feedbackHost is not { } host)
        {
            return;
        }

        _feedbackHost = null;
        host.DetachedFromVisualTree -= FeedbackHostDetached;
        host.IsVisible = false;
        host.Child = null;
        host.ClearValue(DataContextProperty);
        if (FullChatEditor.IsVisible)
        {
            return;
        }

        InlineChatHost.Child = ChatComposer;
    }

    private void ToggleChatEditor(object? sender, RoutedEventArgs args)
    {
        SetChatEditorExpanded(!FullChatEditor.IsVisible);
    }

    internal void SetChatEditorExpanded(bool expanded)
    {
        if (expanded == FullChatEditor.IsVisible)
        {
            return;
        }

        var caret = ChatPromptBox.CaretIndex;
        ChangeChatView(ChatComposer, () => ChatComposer, expanded, () =>
        {
            var inline = _feedbackHost ?? InlineChatHost;
            var source = expanded ? inline : FullChatHost;
            var destination = expanded ? FullChatHost : inline;
            source.Child = null;
            destination.Child = ChatComposer;
            FullChatEditor.IsVisible = expanded;
            ExpandChatInputButton.IsVisible = !expanded;
            ChatPromptBox.MaxHeight = expanded ? double.PositiveInfinity : 200;
        });
        ChatPromptBox.Focus();
        ChatPromptBox.CaretIndex = caret;
    }

    private bool IsChatFocused
    {
        get
        {
            return FullChatEditor.IsVisible || ChatReaderHost.IsVisible || ChatImageViewer.IsVisible;
        }
    }

    private void UpdateChatFocusMode()
    {
        PopupCoordinator.CloseActive();
        var showWorkspace = !IsChatFocused;
        FullChatEditor.IsEnabled = !ChatImageViewer.IsVisible;
        NavigationSplitView.IsVisible = showWorkspace;
        NavigationSplitView.IsEnabled = showWorkspace;
        ExpandedChatTitleBar.IsVisible = !showWorkspace;
        ChatEditorTitleBar.IsVisible = FullChatEditor.IsVisible && !ChatImageViewer.IsVisible;
        ChatReaderTitleHost.IsVisible = ChatReaderHost.IsVisible;
        ChatImageTitleBar.IsVisible = ChatImageViewer.IsVisible;
        TitleBarNavigation.IsVisible = showWorkspace;
        TitleBarActions.IsVisible = showWorkspace;
        WorkspaceFooter.IsVisible = showWorkspace;
    }

    private void CollapseChatViewClicked(object? sender, RoutedEventArgs args)
    {
        CollapseChatView();
    }

    private void CollapseChatView()
    {
        if (ChatImageViewer.IsVisible)
        {
            CloseChatImage();
        }
        else if (ChatReaderHost.IsVisible)
        {
            CloseChatReader(this, EventArgs.Empty);
        }
        else
        {
            SetChatEditorExpanded(false);
        }
    }

    private async void PickChatImage(object? sender, RoutedEventArgs args)
    {
        await ImportChatImagesAsync(async (model, key) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions()
            {
                Title = Localization.Chat.AttachImage,
                AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("PNG, JPEG, WebP") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp",], },],
            }).ConfigureAwait(true);
            await AddImageFilesAsync(model, key, files).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    private void ChatDragOver(object? sender, DragEventArgs args)
    {
        if (!args.DataTransfer.Contains(DataFormat.File) && !args.DataTransfer.Contains(DataFormat.Bitmap))
        {
            return;
        }

        args.DragEffects = DataContext is WorkspaceViewModel { CanTypeChatInput: true, IsAddingChatImages: false, }
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        args.Handled = true;
    }

    private async void DropChatImages(object? sender, DragEventArgs args)
    {
        if (args.Handled)
        {
            return;
        }

        ChatDragOver(sender, args);
        if (!args.Handled || args.DragEffects == DragDropEffects.None)
        {
            return;
        }

        await ImportChatImagesAsync(async (model, key) =>
        {
            if (args.DataTransfer.TryGetFiles() is { Length: > 0, } files)
            {
                await AddImageFilesAsync(model, key, files).ConfigureAwait(true);
                return;
            }

            using var bitmap = args.DataTransfer.TryGetBitmap();
            AddClipboardImage(model, bitmap);
        }).ConfigureAwait(true);
    }

    private async void PasteChatImage(object? sender, RoutedEventArgs args)
    {
        if (args is not PastingFromClipboardEventArgs { Clipboard: { } clipboard, }
            || DataContext is not WorkspaceViewModel { CanTypeChatInput: true, })
        {
            return;
        }

        args.Handled = true;
        await ImportChatImagesAsync(async (model, key) =>
        {
            using var data = await clipboard.TryGetDataAsync().ConfigureAwait(true);
            if (data is null)
            {
                return;
            }

            await PasteChatDataAsync(model, key, data).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    internal async Task PasteChatDataAsync(WorkspaceViewModel model, ChatConversationKey key, IAsyncDataTransfer data)
    {
        if (data.Contains(DataFormat.File) && await data.TryGetFilesAsync().ConfigureAwait(true) is { Length: > 0, } files)
        {
            await AddImageFilesAsync(model, key, files).ConfigureAwait(true);
        }
        else if (data.Contains(DataFormat.Bitmap))
        {
            using var bitmap = await data.TryGetBitmapAsync().ConfigureAwait(true);
            if (key == model.CurrentConversationKey && model.CanTypeChatInput)
            {
                AddClipboardImage(model, bitmap);
            }
        }
        else if (await data.TryGetTextAsync().ConfigureAwait(true) is { Length: > 0, } text
            && key == model.CurrentConversationKey && model.CanTypeChatInput)
        {
            ChatPromptBox.SelectedText = text;
        }
    }

    private static void AddClipboardImage(WorkspaceViewModel model, Bitmap? bitmap)
    {
        if (bitmap is null)
        {
            throw new InvalidDataException();
        }

        using var buffer = new MemoryStream();
        bitmap.Save(buffer, PngBitmapEncoderOptions.Default);
        var image = new ChatImage("image/png", buffer.ToArray());
        AttachImage(model, image);
    }

    private static void AttachImage(WorkspaceViewModel model, ChatImage image)
    {
        Bitmap? preview = DecodeChatImage(image, ChatImageItem.ReadSize(image), 180);
        try
        {
            model.AttachChatImage(image, preview);
            preview = null; // The draft now owns the thumbnail until removal, send or shutdown.
        }
        finally
        {
            preview?.Dispose();
        }
    }

    private async Task ImportChatImagesAsync(Func<WorkspaceViewModel, ChatConversationKey, Task> import)
    {
        if (DataContext is not WorkspaceViewModel { CanTypeChatInput: true, IsAddingChatImages: false, } model)
        {
            return;
        }

        var key = model.CurrentConversationKey;
        model.IsAddingChatImages = true;
        try
        {
            await import(model, key).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (key == model.CurrentConversationKey)
            {
                model.ChatDiagnostic = Localization.Chat.InvalidImage;
            }
        }
        finally
        {
            model.IsAddingChatImages = false;
        }
    }

    private static async Task AddImageFilesAsync(
        WorkspaceViewModel model, ChatConversationKey key, IReadOnlyList<IStorageItem> files)
    {
        var invalid = false;
        foreach (var item in files)
        {
            using var owned = item;
            if (model.CurrentConversationKey != key || !model.CanTypeChatInput)
            {
                continue;
            }

            try
            {
                if (item is not IStorageFile file)
                {
                    invalid = true;
                    continue;
                }

                var stream = await file.OpenReadAsync().ConfigureAwait(true);
                await using var lifetime = stream.ConfigureAwait(true);
                var image = await ReadImageAsync(stream).ConfigureAwait(true);
                if (model.CurrentConversationKey == key && model.CanTypeChatInput)
                {
                    AttachImage(model, image);
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                invalid = true;
            }
        }

        if (files.Count == 0 || model.CurrentConversationKey != key)
        {
            return;
        }

        model.ChatDiagnostic = invalid ? Localization.Chat.InvalidImage : "";
    }

    private void PreviewChatImage(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ChatImageItem item, } || ChatImageViewer.IsVisible)
        {
            return;
        }

        ShowChatImage(item);
    }

    private void ChangeChatImageClicked(object? sender, RoutedEventArgs args)
    {
        MoveChatImage(ReferenceEquals(sender, PreviousChatImageButton) ? -1 : 1);
    }

    private void MoveChatImage(int offset)
    {
        var images = ChatImageStrip.Items;
        if (_previewedChatImage is null || images.Count < 2)
        {
            return;
        }

        var index = images.IndexOf(_previewedChatImage);
        if (index < 0 || images[(index + offset + images.Count) % images.Count] is not ChatImageItem item)
        {
            return;
        }

        ShowChatImage(item);
    }

    private void ShowChatImage(ChatImageItem item)
    {
        try
        {
            _ = item.OriginalSize;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (DataContext is WorkspaceViewModel model)
            {
                model.ChatDiagnostic = Localization.Chat.InvalidImage;
            }

            return;
        }

        Deferred.Attach(OpenWorkspaceSurface);

        // The draft owns the thumbnail. Only the decoded detail belongs to this viewer.
        ChatImageDetail.Source = item.Preview;
        _decodedChatImage?.Dispose();
        _decodedChatImage = null;
        ResetImageView();
        _previewedChatImage = item;
        if (ChatImageLoad.IsCompleted)
        {
            ChatImageLoad = LoadCurrentChatImageAsync();
        }

        ResetChatAnnotation();
        UpdateChatImageNavigation();
        if (ChatImageViewer.IsVisible)
        {
            return;
        }

        if (DataContext is WorkspaceViewModel { IsDictating: true, } recording)
        {
            recording.StopDictationCommand.Execute(null);
        }

        ChangeChatView(ChatImageSurface, () => FindChatThumbnail(item), true, () => ChatImageViewer.IsVisible = true);
        CollapseChatViewButton.Focus();
    }

    private async Task LoadCurrentChatImageAsync()
    {
        // Only one native decode at a time. Fast navigation skips intermediate images.
        while (_previewedChatImage is { } item)
        {
            var size = item.OriginalSize;
            if (size.Width <= item.Preview.PixelSize.Width && size.Height <= item.Preview.PixelSize.Height)
            {
                return;
            }

            Bitmap? detail = null;
            try
            {
                detail = await Task.Run(() => DecodeChatImage(item.Image, size, 8192)).ConfigureAwait(true);
                if (ReferenceEquals(item, _previewedChatImage))
                {
                    ChatImageDetail.Source = detail;
                    _decodedChatImage = detail;
                    detail = null;
                    return;
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                if (ReferenceEquals(item, _previewedChatImage))
                {
                    if (DataContext is WorkspaceViewModel model)
                    {
                        model.ChatDiagnostic = Localization.Chat.InvalidImage;
                    }

                    return;
                }
            }
            finally
            {
                detail?.Dispose();
            }
        }
    }

    private static Bitmap DecodeChatImage(ChatImage image, in PixelSize size, int maxSide)
    {
        var longest = Math.Max(size.Width, size.Height);
        var scale = Math.Min((double)maxSide / longest, Math.Sqrt(24000000d / size.Width / size.Height));
        var pixels = Math.Clamp((int)(scale * longest), 1, longest);
        using var data = OpenChatImageStream(image);
        return size.Width >= size.Height ? Bitmap.DecodeToWidth(data, pixels) : Bitmap.DecodeToHeight(data, pixels);
    }

    private Button? FindChatThumbnail(ChatImageItem? item)
    {
        return item is null ? null : ChatImageStrip.ContainerFromItem(item)?.GetVisualDescendants()
            .OfType<Button>().FirstOrDefault(button => button.Name == "ChatThumbnail");
    }

    private void UpdateChatImageNavigation()
    {
        if (_previewedChatImage is null)
        {
            return;
        }

        var images = ChatImageStrip.Items;
        var index = images.IndexOf(_previewedChatImage);
        if (index < 0)
        {
            CloseChatImage();
            return;
        }

        ChatImageNavigation.IsVisible = images.Count > 1;
        ChatImagePosition.IsVisible = images.Count > 1;
        ChatImagePosition.Text = $"{index + 1} / {images.Count}";
    }

    private void CloseChatImage()
    {
        if (!ChatImageViewer.IsVisible)
        {
            return;
        }

        var item = _previewedChatImage;
        ChangeChatView(ChatImageSurface, () => FindChatThumbnail(item), false, () =>
        {
            ChatImageViewer.IsVisible = false;
            ResetImageView();
            _previewedChatImage = null;
            ResetChatAnnotation();
            ChatImageDetail.Source = null;
            _decodedChatImage?.Dispose();
            _decodedChatImage = null;
        });
        ChatPromptBox.Focus();
    }

    private static MemoryStream OpenChatImageStream(ChatImage image)
    {
        return MemoryMarshal.TryGetArray(image.Content, out var bytes)
            ? new MemoryStream(bytes.Array!, bytes.Offset, bytes.Count, writable: false)
            : new MemoryStream(image.Content.ToArray(), writable: false);
    }

    internal static async Task<ChatImage> ReadImageAsync(Stream stream)
    {
        var buffer = new MemoryStream();
        await using var lifetime = buffer.ConfigureAwait(false);
        var chunk = new byte[81920];
        int count;
        while ((count = await stream.ReadAsync(chunk).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + count > ChatImage.MAX_BYTES)
            {
                throw new InvalidDataException();
            }

            await buffer.WriteAsync(chunk.AsMemory(0, count)).ConfigureAwait(false);
        }

        var bytes = buffer.ToArray();
        var mediaType = bytes switch
        {
            [137, 80, 78, 71, 13, 10, 26, 10, ..] => "image/png",
            [255, 216, 255, ..] => "image/jpeg",
            [82, 73, 70, 70, _, _, _, _, 87, 69, 66, 80, ..] => "image/webp",
            _ => throw new InvalidDataException(),
        };
        return new ChatImage(mediaType, bytes);
    }
}