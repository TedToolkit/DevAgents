// -----------------------------------------------------------------------
// <copyright file="ProjectSetupCategoriesDocument.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Workspaces;

internal sealed record ProjectSetupCategoriesDocument(
    ProjectSetupCategoryEntryDocument? Product,
    ProjectSetupCategoryEntryDocument? Principles,
    ProjectSetupCategoryEntryDocument? Architecture,
    ProjectSetupCategoryEntryDocument? Testing,
    ProjectSetupCategoryEntryDocument? Delivery,
    ProjectSetupCategoryEntryDocument? Other);