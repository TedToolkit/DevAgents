// -----------------------------------------------------------------------
// <copyright file="CommandBlockView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;

using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.Controls;

internal sealed partial class CommandBlockView : UserControl
{
    public static readonly StyledProperty<string> LabelProperty =
        AvaloniaProperty.Register<CommandBlockView, string>(nameof(Label), "");

    public static readonly StyledProperty<string> CommandProperty =
        AvaloniaProperty.Register<CommandBlockView, string>(nameof(Command), "");

    private int _copyVersion;

    public CommandBlockView()
    {
        InitializeComponent();
    }

    public string Label
    {
        get
        {
            return GetValue(LabelProperty);
        }

        set
        {
            SetValue(LabelProperty, value);
        }
    }

    public string Command
    {
        get
        {
            return GetValue(CommandProperty);
        }

        set
        {
            SetValue(CommandProperty, value);
        }
    }

    private async void CopyClicked(object? sender, RoutedEventArgs args)
    {
        if (string.IsNullOrEmpty(Command)
            || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        var version = ++_copyVersion;
        try
        {
            await clipboard.SetTextAsync(Command).ConfigureAwait(true);
            CopyIcon.Kind = MaterialIconKind.Check;
            CopyLabel.Text = Localization.Agents.CopiedShort;
            if (this.TryFindResource("PrototypeConnectionSuccessBrush", ActualThemeVariant, out var resource)
                && resource is IBrush successBrush)
            {
                CopyButton.Foreground = successBrush;
            }

            await Task.Delay(1600).ConfigureAwait(true);
            if (version != _copyVersion)
            {
                return;
            }

            CopyIcon.Kind = MaterialIconKind.ContentCopy;
            CopyLabel.Text = Localization.Agents.CopyCommand;
            CopyButton.ClearValue(ForegroundProperty);
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or NotSupportedException)
        {
            // SelectableTextBlock remains available for manual copy.
        }
    }
}