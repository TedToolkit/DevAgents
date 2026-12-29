// -----------------------------------------------------------------------
// <copyright file="DeliveryPreviewItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media.Imaging;

namespace DevAgents.Desktop.ViewModels;

internal sealed record DeliveryPreviewItem(Guid Bundle, string Path, bool CanRun, Bitmap? Picture, string? Example,
    ReadOnlyMemory<byte> Original, string? Caption = null);