// -----------------------------------------------------------------------
// <copyright file="ReviewThreadState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum ReviewThreadState
{
    Open = 0,

    Resolved = 1,

    Outdated = 2,
}