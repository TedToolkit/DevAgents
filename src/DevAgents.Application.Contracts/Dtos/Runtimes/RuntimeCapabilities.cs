// -----------------------------------------------------------------------
// <copyright file="RuntimeCapabilities.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeCapabilities(
    bool SupportsQuotaTelemetry = true,
    bool SupportsNativeStructuredOutput = true,
    bool SupportsNativeMcp = true,
    RuntimeSandboxLevel SandboxEnforcement = RuntimeSandboxLevel.NativeAndHarness)
{
    public static RuntimeCapabilities OfficialSubscriptionDefault { get; } =
        new(true, true, true, RuntimeSandboxLevel.NativeAndHarness);

    public static RuntimeCapabilities ExternalAcpDefault { get; } =
        new(false, false, false, RuntimeSandboxLevel.HarnessOnly);
}