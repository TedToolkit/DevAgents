// -----------------------------------------------------------------------
// <copyright file="TaskBranchContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Tasks;

internal sealed record TaskBranchContext(string Branch, string Revision, IReadOnlyDictionary<string, string> Guidance,
    string? Diagnostic = null);