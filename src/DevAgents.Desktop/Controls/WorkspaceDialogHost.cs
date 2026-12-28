// -----------------------------------------------------------------------
// <copyright file="WorkspaceDialogHost.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace DevAgents.Desktop.Controls;

/// <summary>One modal layer in the workspace. A nested confirmation uses its own layer.</summary>
internal sealed class WorkspaceDialogHost : Grid
{
    private Control? _previousFocus;

    public WorkspaceDialogHost()
    {
        IsVisible = false;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        PointerPressed += BackdropPressed;
    }

    public event EventHandler? Dismissed;

    public Thickness ContentInset { get; set; }

    internal Control? Active
    {
        get
        {
            return Children.Count > 0 ? Children[0] : null;
        }
    }

    internal void Show(Control content)
    {
        if (Active is not null)
        {
            return;
        }

        _previousFocus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;
        content.Margin += ContentInset;
        Children.Add(content);
        IsVisible = true;
        if (!content.Focusable)
        {
            return;
        }

        content.Focus();
    }

    internal void Dismiss()
    {
        if (Active is not { } content)
        {
            return;
        }

        IsVisible = false;
        Children.Clear();
        content.Margin -= ContentInset;
        var focus = _previousFocus;
        _previousFocus = null;
        if (focus is { IsEffectivelyVisible: true, } && focus.IsAttachedToVisualTree())
        {
            focus.Focus();
        }

        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    private void BackdropPressed(object? sender, PointerPressedEventArgs args)
    {
        if (!ReferenceEquals(args.Source, this))
        {
            return;
        }

        args.Handled = true;
        Dismiss();
    }
}