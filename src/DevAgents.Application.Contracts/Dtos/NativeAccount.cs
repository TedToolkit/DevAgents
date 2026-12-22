// -----------------------------------------------------------------------
// <copyright file="NativeAccount.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record NativeAccount(long Id, string Login)
{
    public string? DisplayName { get; init; }

    public Uri? AvatarUrl { get; init; }
}