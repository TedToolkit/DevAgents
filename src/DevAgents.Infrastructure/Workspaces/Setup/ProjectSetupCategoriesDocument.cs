// -----------------------------------------------------------------------
// <copyright file="ProjectSetupCategoriesDocument.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProjectSetupCategoryEntryDocument? Other,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProjectSetupCategoryEntryDocument? Issues = null);