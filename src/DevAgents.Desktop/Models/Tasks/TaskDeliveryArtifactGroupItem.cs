// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryArtifactGroupItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record TaskDeliveryArtifactGroupItem(
    TaskDeliveryArtifactCategory Category,
    string Title,
    IReadOnlyList<TaskDeliveryArtifactItem> Items);