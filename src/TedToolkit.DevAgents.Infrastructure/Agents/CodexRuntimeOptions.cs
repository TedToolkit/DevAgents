// -----------------------------------------------------------------------
// <copyright file="CodexRuntimeOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Infrastructure.Agents;

public sealed record CodexRuntimeOptions(string? Executable = null)
{
    internal IReadOnlyList<string> PrefixArguments { get; init; } = [];

    internal string? PassengerExecutableOverride { get; init; }
}