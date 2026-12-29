// -----------------------------------------------------------------------
// <copyright file="ScopeProject.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed record ScopeProject(WorkspaceRootNode Root, WorkspaceProjectEntry Entry, ProjectObservation Observation,
    WorkspaceProjectPreview? Preview, string Path)
{
    public ProjectRegistration Registration
    {
        get
        {
            return Observation.Registration;
        }
    }
}