// -----------------------------------------------------------------------
// <copyright file="LifecycleEdge.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record LifecycleEdge<TState>(TState From, LifecycleTrigger Trigger, TState To, bool Core)
    where TState : struct, Enum
{
    internal static IReadOnlyList<LifecycleEdge<TState>> FromRoutes(
        IReadOnlyList<TransitionMetadata<TState>> routes, Func<TState, LifecycleTrigger, bool> isCore)
    {
        return Array.AsReadOnly(routes.Select(route =>
        {
            // Allows and the diagrams describe unconditional edges only.
            if (route.Guard is not null || route.IsFallback || !route.Trigger.EndsWith("Async", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Unsupported lifecycle route {route.Trigger}.");
            }

            var trigger = Enum.Parse<LifecycleTrigger>(route.Trigger.AsSpan(..^"Async".Length));
            return new LifecycleEdge<TState>(route.Source, trigger, route.Destination, isCore(route.Source, trigger));
        }).ToArray());
    }
}