// -----------------------------------------------------------------------
// <copyright file="AccountStatusRow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

internal sealed partial class AccountStatusRow : UserControl
{
    public static readonly StyledProperty<Control?> LeadingContentProperty =
        AvaloniaProperty.Register<AccountStatusRow, Control?>(nameof(LeadingContent));

    public static readonly StyledProperty<string> PrimaryTextProperty =
        AvaloniaProperty.Register<AccountStatusRow, string>(nameof(PrimaryText), "");

    public static readonly StyledProperty<string?> SecondaryTextProperty =
        AvaloniaProperty.Register<AccountStatusRow, string?>(nameof(SecondaryText));

    public static readonly StyledProperty<string?> TertiaryTextProperty =
        AvaloniaProperty.Register<AccountStatusRow, string?>(nameof(TertiaryText));

    public static readonly StyledProperty<bool> ShowTertiaryTextProperty =
        AvaloniaProperty.Register<AccountStatusRow, bool>(nameof(ShowTertiaryText), true);

    public static readonly StyledProperty<bool> IsConnectedProperty =
        AvaloniaProperty.Register<AccountStatusRow, bool>(nameof(IsConnected));

    public static readonly StyledProperty<bool> IsConnectingProperty =
        AvaloniaProperty.Register<AccountStatusRow, bool>(nameof(IsConnecting));

    public static readonly StyledProperty<string?> StatusTextProperty =
        AvaloniaProperty.Register<AccountStatusRow, string?>(nameof(StatusText));

    public static readonly StyledProperty<string?> StatusFootnoteProperty =
        AvaloniaProperty.Register<AccountStatusRow, string?>(nameof(StatusFootnote));

    public static readonly StyledProperty<bool> ShowStatusFootnoteProperty =
        AvaloniaProperty.Register<AccountStatusRow, bool>(nameof(ShowStatusFootnote));

    public static readonly StyledProperty<ICommand?> ReconnectCommandProperty =
        AvaloniaProperty.Register<AccountStatusRow, ICommand?>(nameof(ReconnectCommand));

    public static readonly StyledProperty<object?> ReconnectCommandParameterProperty =
        AvaloniaProperty.Register<AccountStatusRow, object?>(nameof(ReconnectCommandParameter));

    public static readonly StyledProperty<Control?> TrailingActionsProperty =
        AvaloniaProperty.Register<AccountStatusRow, Control?>(nameof(TrailingActions));

    static AccountStatusRow()
    {
        var visualProperties = new AvaloniaProperty[]
        {
            TertiaryTextProperty,
            ShowTertiaryTextProperty,
            IsConnectedProperty,
            IsConnectingProperty,
            StatusTextProperty,
            StatusFootnoteProperty,
            ShowStatusFootnoteProperty,
            ReconnectCommandProperty,
        };
        foreach (var property in visualProperties)
        {
            property.Changed.AddClassHandler<AccountStatusRow>((control, _) => control.UpdateVisualState());
        }
    }

    public AccountStatusRow()
    {
        InitializeComponent();
        UpdateVisualState();
    }

    public Control? LeadingContent
    {
        get
        {
            return GetValue(LeadingContentProperty);
        }

        set
        {
            SetValue(LeadingContentProperty, value);
        }
    }

    public string PrimaryText
    {
        get
        {
            return GetValue(PrimaryTextProperty);
        }

        set
        {
            SetValue(PrimaryTextProperty, value);
        }
    }

    public string? SecondaryText
    {
        get
        {
            return GetValue(SecondaryTextProperty);
        }

        set
        {
            SetValue(SecondaryTextProperty, value);
        }
    }

    public string? TertiaryText
    {
        get
        {
            return GetValue(TertiaryTextProperty);
        }

        set
        {
            SetValue(TertiaryTextProperty, value);
        }
    }

    public bool ShowTertiaryText
    {
        get
        {
            return GetValue(ShowTertiaryTextProperty);
        }

        set
        {
            SetValue(ShowTertiaryTextProperty, value);
        }
    }

    public bool IsConnected
    {
        get
        {
            return GetValue(IsConnectedProperty);
        }

        set
        {
            SetValue(IsConnectedProperty, value);
        }
    }

    public bool IsConnecting
    {
        get
        {
            return GetValue(IsConnectingProperty);
        }

        set
        {
            SetValue(IsConnectingProperty, value);
        }
    }

    public string? StatusText
    {
        get
        {
            return GetValue(StatusTextProperty);
        }

        set
        {
            SetValue(StatusTextProperty, value);
        }
    }

    public string? StatusFootnote
    {
        get
        {
            return GetValue(StatusFootnoteProperty);
        }

        set
        {
            SetValue(StatusFootnoteProperty, value);
        }
    }

    public bool ShowStatusFootnote
    {
        get
        {
            return GetValue(ShowStatusFootnoteProperty);
        }

        set
        {
            SetValue(ShowStatusFootnoteProperty, value);
        }
    }

    public ICommand? ReconnectCommand
    {
        get
        {
            return GetValue(ReconnectCommandProperty);
        }

        set
        {
            SetValue(ReconnectCommandProperty, value);
        }
    }

    public object? ReconnectCommandParameter
    {
        get
        {
            return GetValue(ReconnectCommandParameterProperty);
        }

        set
        {
            SetValue(ReconnectCommandParameterProperty, value);
        }
    }

    public Control? TrailingActions
    {
        get
        {
            return GetValue(TrailingActionsProperty);
        }

        set
        {
            SetValue(TrailingActionsProperty, value);
        }
    }

    private void UpdateVisualState()
    {
        LoadingStatusPanel.IsVisible = IsConnecting;
        ConnectedStatusPanel.IsVisible = !IsConnecting && IsConnected;
        DisconnectedStatusPanel.IsVisible = !IsConnecting && !IsConnected;
        ReconnectButton.IsVisible = !IsConnecting && !IsConnected && ReconnectCommand is not null;
        TertiaryTextBlock.IsVisible = ShowTertiaryText && !string.IsNullOrWhiteSpace(TertiaryText);
        StatusFootnoteText.IsVisible = ShowStatusFootnote && !string.IsNullOrWhiteSpace(StatusFootnote);

        LoadingStatusText.Text = string.IsNullOrWhiteSpace(StatusText) ? Localization.Agents.Connecting : StatusText;
        ConnectedStatusText.Text = string.IsNullOrWhiteSpace(StatusText) ? Localization.Common.Connected : StatusText;
        DisconnectedStatusText.Text = string.IsNullOrWhiteSpace(StatusText)
            ? Localization.Connection.ReconnectRequired
            : StatusText;
    }
}