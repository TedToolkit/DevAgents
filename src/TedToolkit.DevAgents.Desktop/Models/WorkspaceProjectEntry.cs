// -----------------------------------------------------------------------
// <copyright file="WorkspaceProjectEntry.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record WorkspaceProjectEntry(string Name, string Group, string RelativePath, GitCheckout? Checkout,
    ProjectObservation? Project);