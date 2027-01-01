// -----------------------------------------------------------------------
// <copyright file="QuerySuggestion.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

internal sealed record QuerySuggestion(QueryOption Option, string Query, int Caret);