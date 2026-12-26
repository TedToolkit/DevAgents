// -----------------------------------------------------------------------
// <copyright file="BatchDefinitionRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Issues;

internal sealed record BatchDefinitionRequest(ObservedIssue Source, IssueAnnotation? Annotation, NativeIssueDiscussion Discussion,
    IssueDefinition? PreviousDefinition, string? OwnerGuidance);