// -----------------------------------------------------------------------
// <copyright file="EngineeringToolsService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;

namespace TedToolkit.DevAgents.Application.EngineeringTools;

[Singleton<IEngineeringToolsService>]
public sealed class EngineeringToolsService(IEngineeringToolLocator locator) : IEngineeringToolsService
{
    public EngineeringToolStatus InspectPassenger()
    {
        var executable = locator.FindPassenger();
        return new(executable is not null, executable);
    }
}