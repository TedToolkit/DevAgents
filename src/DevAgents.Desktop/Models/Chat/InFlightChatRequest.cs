// -----------------------------------------------------------------------
// <copyright file="InFlightChatRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record InFlightChatRequest(
    CancellationTokenSource CancellationSource,
    ChatMessage OptimisticOwnerMessage,
    DateTimeOffset StartedAt,
    string ScopeTitle,
    string ProjectLabel,
    MaterialIconKind Icon);