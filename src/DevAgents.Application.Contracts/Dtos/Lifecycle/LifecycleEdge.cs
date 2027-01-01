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
        IReadOnlyList<TransitionMetadata<TState, LifecycleTrigger>> routes, Func<TState, LifecycleTrigger, bool> isCore)
    {
        return Array.AsReadOnly(routes.Select(route => new LifecycleEdge<TState>(
            route.Source, route.Trigger, route.Destination, isCore(route.Source, route.Trigger))).ToArray());
    }
}