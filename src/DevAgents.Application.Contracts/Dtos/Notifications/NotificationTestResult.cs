// -----------------------------------------------------------------------
// <copyright file="NotificationTestResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Result of an explicit test notification or manual digest trigger.</summary>
public sealed record NotificationTestResult(
    bool Succeeded,
    string Message,
    string? DiagnosticDetail = null);