// -----------------------------------------------------------------------
// <copyright file="GitIgnoreMatchResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Projects;

public sealed record GitIgnoreMatchResult(IReadOnlyList<string> MatchedPaths, IReadOnlyList<string> Warnings);