// -----------------------------------------------------------------------
// <copyright file="TaskBranchContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal sealed record TaskBranchContext(string Branch, string Revision, IReadOnlyDictionary<string, string> Guidance,
    string? Diagnostic = null, [property: JsonIgnore] ProjectSetupObservation? Setup = null);