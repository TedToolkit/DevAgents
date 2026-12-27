// -----------------------------------------------------------------------
// <copyright file="RuntimeStateChangedEventArgs.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed class RuntimeStateChangedEventArgs(RuntimeSettingsState state) : EventArgs
{
    public RuntimeSettingsState State { get; } = state;
}