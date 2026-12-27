// -----------------------------------------------------------------------
// <copyright file="ISingleInstanceLease.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Services;

public interface ISingleInstanceLease : IDisposable
{
    bool IsPrimary { get; }

    event EventHandler? ActivationRequested;
}