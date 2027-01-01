// -----------------------------------------------------------------------
// <copyright file="GitHubGraphQlRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Reviews;

internal sealed record GitHubGraphQlRequest(
    string Query,
    IReadOnlyDictionary<string, object?> Variables);