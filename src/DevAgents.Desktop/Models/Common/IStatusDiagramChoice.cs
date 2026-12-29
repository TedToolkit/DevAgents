// -----------------------------------------------------------------------
// <copyright file="IStatusDiagramChoice.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal interface IStatusDiagramChoice<out TStatus> : IStatusSummaryChoice
{
    TStatus Status { get; }
}