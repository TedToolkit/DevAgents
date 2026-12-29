// -----------------------------------------------------------------------
// <copyright file="ReviewProviderInlineComment.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Reviews;

public sealed record ReviewProviderInlineComment(
    string FindingId,
    string Path,
    ReviewDiffSide Side,
    int Line,
    int? StartLine,
    string Body);