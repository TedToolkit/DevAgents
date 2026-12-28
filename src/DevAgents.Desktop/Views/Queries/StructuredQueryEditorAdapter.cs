// -----------------------------------------------------------------------
// <copyright file="StructuredQueryEditorAdapter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed record StructuredQueryEditorAdapter(
    StructuredQueryEngine Engine,
    Func<WorkspaceBrowserViewModel, string> GetQuery,
    Action<WorkspaceBrowserViewModel, string> SetQuery,
    Func<WorkspaceBrowserViewModel, string> GetQueryText,
    Action<WorkspaceBrowserViewModel, string> SetQueryText,
    Func<WorkspaceBrowserViewModel, IReadOnlyList<QueryOption>> GetOptions,
    Action<WorkspaceBrowserViewModel> Commit,
    Action<WorkspaceBrowserViewModel> Apply,
    Action<WorkspaceBrowserViewModel> Clear,
    Action<WorkspaceBrowserViewModel, QueryChip> RemoveChip,
    Func<QueryOption, string, bool>? OptionFilter = null,
    Func<QueryOption, string?>? OptionGroupSortKey = null);