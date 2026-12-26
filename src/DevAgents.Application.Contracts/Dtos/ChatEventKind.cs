// -----------------------------------------------------------------------
// <copyright file="ChatEventKind.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum ChatEventKind
{
    Info = 0,

    Success = 1,

    Warning = 2,

    Failure = 3,
}