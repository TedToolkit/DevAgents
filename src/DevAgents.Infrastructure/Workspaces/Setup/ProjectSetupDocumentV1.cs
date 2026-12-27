// -----------------------------------------------------------------------
// <copyright file="ProjectSetupDocumentV1.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Workspaces;

internal sealed record ProjectSetupDocumentV1(
    int SchemaVersion,
    string? VerificationScript,
    ProjectSetupCategoriesDocumentV1 Categories);