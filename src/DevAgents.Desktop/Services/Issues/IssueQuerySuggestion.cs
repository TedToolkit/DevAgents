// -----------------------------------------------------------------------
// <copyright file="IssueQuerySuggestion.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

internal sealed record IssueQuerySuggestion(IssueQueryOption Option, string Query, int Caret);