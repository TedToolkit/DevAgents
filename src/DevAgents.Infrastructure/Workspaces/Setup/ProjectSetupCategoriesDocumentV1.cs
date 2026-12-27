// -----------------------------------------------------------------------
// <copyright file="ProjectSetupCategoriesDocumentV1.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Workspaces;

internal sealed record ProjectSetupCategoriesDocumentV1(
    IReadOnlyList<string> Product,
    IReadOnlyList<string> Principles,
    IReadOnlyList<string> Architecture,
    IReadOnlyList<string> Testing,
    IReadOnlyList<string> Delivery,
    IReadOnlyList<string> Other);