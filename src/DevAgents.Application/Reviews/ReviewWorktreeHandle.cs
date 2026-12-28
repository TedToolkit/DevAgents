// -----------------------------------------------------------------------
// <copyright file="ReviewWorktreeHandle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Reviews;

public sealed record ReviewWorktreeHandle(
    string CheckoutPath,
    string WorktreePath,
    string HeadSha,
    string? BaseSha,
    bool IsIsolatedWorktree,
    bool Reused);