// -----------------------------------------------------------------------
// <copyright file="RuntimeConnection.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum RuntimeConnection
{
    Unknown = 0,

    MissingRuntime = 1,

    SignInRequired = 2,

    UnsupportedAuthentication = 3,

    Connected = 4,

    Failed = 5,
}