// -----------------------------------------------------------------------
// <copyright file="WorkspaceFlyout.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Controls.Templates;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Controls;

/// <summary>Provides a themed surface and shared outside-click dismissal for workspace content flyouts.</summary>
internal sealed class WorkspaceFlyout : Flyout
{
    private Control? _inlineHost;

    public WorkspaceFlyout()
    {
        FlyoutPresenterClasses.Add("workspacePopup");
        PopupCoordinator.Register(this);
    }

    /// <summary>Constructs infrequently used popup controls on first open and retains their state across reopens.</summary>
    public IDataTemplate? DeferredContent { get; set; }

    public bool IsCompact
    {
        get
        {
            return FlyoutPresenterClasses.Contains("compact");
        }

        set
        {
            FlyoutPresenterClasses.Set("compact", value);
        }
    }

    /// <summary>Keeps frequently used, fixed-position content attached between opens.</summary>
    internal void UseInlineHost(Control anchor, Control host)
    {
        _inlineHost = host;
        PopupCoordinator.RegisterInline(anchor, host, Hide);
    }

    internal object? EnsureContent(Control anchor)
    {
        return Content ??= DeferredContent?.Build(anchor.DataContext);
    }

    protected override bool ShowAtCore(Control placementTarget, bool showAtPointer)
    {
        EnsureContent(placementTarget);
        if (_inlineHost is null)
        {
            return base.ShowAtCore(placementTarget, showAtPointer);
        }

        // Avalonia also calls ShowAtCore and HideCore when the bound IsOpen value changes.
        if (_inlineHost.IsVisible)
        {
            return true;
        }

        PopupCoordinator.CloseActive();
        Target = placementTarget;
        var opening = new CancelEventArgs();
        OnOpening(opening);
        if (opening.Cancel)
        {
            Target = null;
            return false;
        }

        _inlineHost.IsVisible = true;
        IsOpen = true;
        OnOpened();
        return true;
    }

    protected override bool HideCore(bool canCancel)
    {
        if (_inlineHost is null)
        {
            return base.HideCore(canCancel);
        }

        if (!_inlineHost.IsVisible)
        {
            return true;
        }

        var closing = new CancelEventArgs();
        OnClosing(closing);
        if (canCancel && closing.Cancel)
        {
            return false;
        }

        _inlineHost.IsVisible = false;
        IsOpen = false;

        // The button checks Target in its Closed handler to reset its toggle state.
        OnClosed();
        Target = null;
        return true;
    }

    public bool IsFrameless
    {
        get
        {
            return FlyoutPresenterClasses.Contains("frameless");
        }

        set
        {
            FlyoutPresenterClasses.Set("frameless", value);
        }
    }
}