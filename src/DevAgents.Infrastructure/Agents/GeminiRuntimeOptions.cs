// -----------------------------------------------------------------------
// <copyright file="GeminiRuntimeOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Agents;

public sealed record GeminiRuntimeOptions(string? Executable = null)
{
    internal string? ConfigDirectoryOverride { get; init; }

    internal IReadOnlyList<string> PrefixArguments { get; init; } = [];

    internal string? PassengerExecutableOverride { get; init; }
}