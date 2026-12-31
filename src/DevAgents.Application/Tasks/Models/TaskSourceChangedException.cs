// -----------------------------------------------------------------------
// <copyright file="TaskSourceChangedException.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

internal sealed class TaskSourceChangedException : InvalidOperationException
{
    public TaskSourceChangedException()
    {
    }

    public TaskSourceChangedException(string message)
        : base(message)
    {
    }

    public TaskSourceChangedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}