// -----------------------------------------------------------------------
// <copyright file="PreparationQueueChangedEventArgs.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed class PreparationQueueChangedEventArgs(PreparationQueueSnapshot snapshot) : EventArgs
{
    public PreparationQueueSnapshot Snapshot { get; } = snapshot;
}