// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryPreview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskDeliveryPreview(string RelativePath, bool CanRun = false,
    ReadOnlyMemory<byte> Image = default, string? Example = null, string? Caption = null);