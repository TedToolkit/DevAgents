// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowActor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum TaskWorkflowActor
{
    Agent = 0,

    Harness = 1,

    Human = 2,
}