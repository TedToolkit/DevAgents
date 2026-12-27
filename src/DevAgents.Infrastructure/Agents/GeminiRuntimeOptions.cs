// -----------------------------------------------------------------------
// <copyright file="GeminiRuntimeOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Agents;

public sealed record GeminiRuntimeOptions(string? Executable = null)
{
    internal string? ConfigDirectoryOverride { get; init; }

    internal IReadOnlyList<string> PrefixArguments { get; init; } = [];

    internal string? PassengerExecutableOverride { get; init; }
}