// -----------------------------------------------------------------------
// <copyright file="ReviewVerdict.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum ReviewVerdict
{
    Comment = 0,

    RequestChanges = 1,

    Approve = 2,
}