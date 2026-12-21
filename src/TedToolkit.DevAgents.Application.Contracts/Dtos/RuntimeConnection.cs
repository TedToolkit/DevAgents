// -----------------------------------------------------------------------
// <copyright file="RuntimeConnection.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public enum RuntimeConnection
{
    Unknown = 0,

    MissingRuntime = 1,

    SignInRequired = 2,

    UnsupportedAuthentication = 3,

    Connected = 4,

    Failed = 5,
}