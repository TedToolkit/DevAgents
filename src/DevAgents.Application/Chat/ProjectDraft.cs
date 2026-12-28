// -----------------------------------------------------------------------
// <copyright file="ProjectDraft.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Chat;

internal sealed record ProjectDraft(int Account, int Workspace, string Owner, string Name, bool IsPrivate, string Brief,
    IReadOnlyList<ProjectDraftFile> Files);