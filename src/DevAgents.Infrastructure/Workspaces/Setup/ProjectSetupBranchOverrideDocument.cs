// -----------------------------------------------------------------------
// <copyright file="ProjectSetupBranchOverrideDocument.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Infrastructure.Workspaces;

internal sealed record ProjectSetupBranchOverrideDocument(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProjectSetupVerificationOverrideDocument? Verification = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ProjectSetupCategoriesDocument? Categories = null);