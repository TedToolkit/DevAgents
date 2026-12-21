// -----------------------------------------------------------------------
// <copyright file="RuntimeStateChangedEventArgs.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed class RuntimeStateChangedEventArgs(RuntimeSettingsState state) : EventArgs
{
    public RuntimeSettingsState State { get; } = state;
}