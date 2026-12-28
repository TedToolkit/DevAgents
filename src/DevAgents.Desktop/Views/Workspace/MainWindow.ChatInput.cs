// -----------------------------------------------------------------------
// <copyright file="MainWindow.ChatInput.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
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
        var source = expanded ? InlineChatHost : FullChatHost;
        var destination = expanded ? FullChatHost : InlineChatHost;
        source.Child = null;
        destination.Child = ChatComposer;
        NavigationSplitView.IsVisible = !expanded;
        FullChatEditor.IsVisible = expanded;
        ExpandChatInputButton.IsVisible = !expanded;
        CollapseChatInputButton.IsVisible = expanded;
        ChatPromptBox.MaxHeight = expanded ? double.PositiveInfinity : 200;
        ChatPromptBox.Focus();
        ChatPromptBox.CaretIndex = caret;
    }

    private void FullChatEditorKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape)
        {
            return;
        }

        SetChatEditorExpanded(false);
        args.Handled = true;
    }

    private async void PickChatImage(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel model || !model.CanTypeChatInput)
        {
            return;
        }

        var key = model.CurrentConversationKey;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions()
            {
                Title = Localization.Chat.AttachImage,
                FileTypeFilter = [new FilePickerFileType("PNG, JPEG, WebP") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp",], },],
            }).ConfigureAwait(true);
            if (files.Count == 0)
            {
                return;
            }

            using var file = files[0];
            var stream = await file.OpenReadAsync().ConfigureAwait(true);
            await using var lifetime = stream.ConfigureAwait(true);
            var image = await ReadImageAsync(stream).ConfigureAwait(true);
            if (model.CurrentConversationKey != key || !model.CanTypeChatInput)
            {
                return;
            }

            var preview = CreatePreview(image);
            model.AttachChatImage(image, preview);
            model.ChatDiagnostic = "";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (key == model.CurrentConversationKey)
            {
                model.ChatDiagnostic = Localization.Chat.InvalidImage;
            }
        }
    }

    private static Bitmap CreatePreview(ChatImage image)
    {
        using var data = new MemoryStream(image.Content.ToArray());
        return Bitmap.DecodeToWidth(data, 180);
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