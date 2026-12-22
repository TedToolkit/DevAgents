// -----------------------------------------------------------------------
// <copyright file="ConnectionAvatarView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

internal sealed partial class ConnectionAvatarView : UserControl
{
    public ConnectionAvatarView()
    {
        InitializeComponent();
        DataContextChanged += OnAccountChanged;
    }

    private void OnAccountChanged(object? sender, EventArgs args)
    {
        var account = DataContext as ConnectionObservation;
        AccountAvatar.Source = ProjectAvatarImages.GetBase64(account?.Profile?.AvatarBase64);
        AccountIcon.IsVisible = AccountAvatar.Source is null;
    }
}