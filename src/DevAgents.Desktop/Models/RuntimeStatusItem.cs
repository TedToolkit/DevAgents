// -----------------------------------------------------------------------
// <copyright file="RuntimeStatusItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record RuntimeStatusItem(
    RuntimeKind Runtime,
    bool IsConnected,
    bool IsStale,
    bool IsExhausted,
    bool IsSplit,
    double? PrimaryPercent,
    double? SecondaryPercent,
    Guid? ProfileId = null,
    bool IsLoading = false);