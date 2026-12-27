// -----------------------------------------------------------------------
// <copyright file="ConnectionAvatarView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

internal sealed partial class ConnectionAvatarView : UserControl
{
    public static readonly StyledProperty<bool> ShowStatusProperty =
        AvaloniaProperty.Register<ConnectionAvatarView, bool>(nameof(ShowStatus));

    private string? _avatarData;

    public ConnectionAvatarView()
    {
        InitializeComponent();
        DataContextChanged += OnAccountChanged;
    }

    public bool ShowStatus
    {
        get
        {
            return GetValue(ShowStatusProperty);
        }

        set
        {
            SetValue(ShowStatusProperty, value);
        }
    }

    private void OnAccountChanged(object? sender, EventArgs args)
    {
        var account = DataContext as ConnectionObservation;
        var avatar = account?.Profile?.AvatarBase64;
        if (_avatarData != avatar)
        {
            _avatarData = avatar;
            AccountAvatar.Source = ProjectAvatarImages.GetBase64(avatar);
        }

        AccountIcon.IsVisible = AccountAvatar.Source is null;
        ConnectedDot.IsVisible = account is { Connected: true, };
        DisconnectedDot.IsVisible = account is { Connected: false, };
    }
}