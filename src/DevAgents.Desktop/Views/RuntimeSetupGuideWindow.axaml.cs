// -----------------------------------------------------------------------
// <copyright file="RuntimeSetupGuideWindow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.InteropServices;

using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Views;

internal sealed partial class RuntimeSetupGuideWindow : Window
{
    public RuntimeSetupGuideWindow()
    {
        InitializeComponent();
        SelectProvider(RuntimeKind.Codex);
    }

    public static Task ShowGuideAsync(Window owner, RuntimeKind initialRuntime)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var window = new RuntimeSetupGuideWindow();
        window.SelectProvider(initialRuntime);
        return window.ShowDialog(owner);
    }

    private void SelectProvider(RuntimeKind runtime)
    {
        var isGemini = runtime is RuntimeKind.Gemini or RuntimeKind.Antigravity;
        var isClaude = runtime == RuntimeKind.ClaudeCode;
        var isCodex = !isGemini && !isClaude;

        CodexGuidePanel.IsVisible = isCodex;
        GeminiGuidePanel.IsVisible = isGemini;
        ClaudeGuidePanel.IsVisible = isClaude;

        CodexTabButton.Classes.Set("active", isCodex);
        GeminiTabButton.Classes.Set("active", isGemini);
        ClaudeTabButton.Classes.Set("active", isClaude);
    }

    private void CodexTabClicked(object? sender, RoutedEventArgs args)
    {
        SelectProvider(RuntimeKind.Codex);
    }

    private void GeminiTabClicked(object? sender, RoutedEventArgs args)
    {
        SelectProvider(RuntimeKind.Gemini);
    }

    private void ClaudeTabClicked(object? sender, RoutedEventArgs args)
    {
        SelectProvider(RuntimeKind.ClaudeCode);
    }

    private void CloseClicked(object? sender, RoutedEventArgs args)
    {
        Close();
    }

    private async void CopyCommandClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string text, } || Clipboard is not { } clipboard)
        {
            return;
        }

        try
        {
            await clipboard.SetTextAsync(text).ConfigureAwait(true);
            CopiedStatusText.IsVisible = true;
            await Task.Delay(1800).ConfigureAwait(true);
            CopiedStatusText.IsVisible = false;
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or NotSupportedException)
        {
            // SelectableTextBlock remains available for manual copy.
        }
    }

    private async void OpenDocsClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string url, }
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return;
        }

        try
        {
            await Launcher.LaunchUriAsync(uri).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or NotSupportedException)
        {
            // Ignore launcher unavailability.
        }
    }
}