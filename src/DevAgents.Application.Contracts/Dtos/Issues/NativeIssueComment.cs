// -----------------------------------------------------------------------
// <copyright file="NativeIssueComment.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record NativeIssueComment(long Id, NativeAccount? Author, string Body, DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt, Uri? Url = null);