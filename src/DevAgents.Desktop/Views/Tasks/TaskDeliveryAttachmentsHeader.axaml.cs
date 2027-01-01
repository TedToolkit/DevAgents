// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryAttachmentsHeader.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskDeliveryAttachmentsHeader : UserControl
{
    public TaskDeliveryAttachmentsHeader()
    {
        InitializeComponent();
        Services.PopupCoordinator.Register(MoreAttachments.Flyout);
    }
}