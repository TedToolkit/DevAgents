// -----------------------------------------------------------------------
// <copyright file="SnapshotTransitions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application.Contracts.Dtos;

internal static class SnapshotTransitions
{
    internal static bool Allows<T>(this IReadOnlyList<TransitionMetadata<T>> routes, T source, T destination)
        where T : struct, Enum
    {
        var comparer = EqualityComparer<T>.Default;
        for (var i = 0; i < routes.Count; i++)
        {
            var route = routes[i];
            if (comparer.Equals(route.Source, source) && comparer.Equals(route.Destination, destination))
            {
                return route.Guard is null && !route.IsFallback;
            }
        }

        return false;
    }
}