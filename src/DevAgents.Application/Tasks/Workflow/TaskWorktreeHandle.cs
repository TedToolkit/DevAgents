// -----------------------------------------------------------------------
// <copyright file="TaskWorktreeHandle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public sealed record TaskWorktreeHandle(
    string CheckoutPath,
    string WorktreePath,
    string BranchName,
    string BaseCommitSha,
    bool Reused);