// -----------------------------------------------------------------------
// <copyright file="PlanningCheckout.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Projects;

public sealed class PlanningCheckout(string directory, Func<ValueTask> release) : IAsyncDisposable
{
    private Func<ValueTask>? _release = release;

    public string Directory { get; } = directory;

    public ValueTask DisposeAsync()
    {
        return Interlocked.Exchange(ref _release, null)?.Invoke() ?? ValueTask.CompletedTask;
    }
}