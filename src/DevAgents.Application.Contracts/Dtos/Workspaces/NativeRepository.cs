// -----------------------------------------------------------------------
// <copyright file="NativeRepository.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record NativeRepository(long Id, long OwnerId, string FullName, string DefaultBranch, bool HasIssues,
    string? Description = null, Uri? AvatarUrl = null)
{
    public bool? IsPrivate { get; init; }
}