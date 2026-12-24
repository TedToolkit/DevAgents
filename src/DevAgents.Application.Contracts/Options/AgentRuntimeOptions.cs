// -----------------------------------------------------------------------
// <copyright file="AgentRuntimeOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Options;

public sealed class AgentRuntimeOptions
{
    public const string SECTION_NAME = "Runtimes";

    public TimeSpan CodexProbeTimeout { get; set; } = TimeSpan.FromSeconds(20);

    public TimeSpan GeminiProbeTimeout { get; set; } = TimeSpan.FromSeconds(15);

    public TimeSpan StandardTimeout { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan ExecutionTimeout { get; set; } = TimeSpan.FromMinutes(10);

    public TimeSpan CleanupTimeout { get; set; } = TimeSpan.FromSeconds(5);

    public int UsageStaleMultiplier { get; set; } = 2;

    public TimeSpan UsagePopupMinCooldown { get; set; } = TimeSpan.FromSeconds(5);

    public TimeSpan UsagePopupMaxCooldown { get; set; } = TimeSpan.FromSeconds(30);

    public int UsagePopupCooldownDivisor { get; set; } = 4;
}