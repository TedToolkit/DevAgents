// -----------------------------------------------------------------------
// <copyright file="ProjectSetupCategoriesDocument.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Infrastructure.Workspaces;

internal sealed record ProjectSetupCategoriesDocument(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProjectSetupCategoryEntryDocument? Product,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProjectSetupCategoryEntryDocument? Principles,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProjectSetupCategoryEntryDocument? Architecture,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProjectSetupCategoryEntryDocument? Testing,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProjectSetupCategoryEntryDocument? Delivery,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProjectSetupCategoryEntryDocument? Other);