// -----------------------------------------------------------------------
// <copyright file="DeliveryLifecycle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

internal static class DeliveryLifecycle
{
    internal static void Check(string? current, string? next)
    {
        // Unphased legacy records acquire their first phase when next observed.
        if (current == next || string.IsNullOrEmpty(current))
        {
            return;
        }

        Lifecycle.RequireRoute(DeliveryMachine.Transitions, Parse(current), Parse(next));
    }

    private static DeliveryPhase Parse(string? phase)
    {
        if (phase is null)
        {
            throw new InvalidOperationException("Cannot discard an active delivery phase.");
        }

        // Persisted names are exact. TryParse alone also accepts numbers, whitespace and comma-separated names.
        return Enum.TryParse<DeliveryPhase>(phase, out var value) && Enum.GetName(value) == phase
            ? value
            : throw new InvalidOperationException($"Unknown delivery phase {phase}.");
    }
}