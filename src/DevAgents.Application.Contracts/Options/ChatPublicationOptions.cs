// -----------------------------------------------------------------------
// <copyright file="ChatPublicationOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Options;

public sealed class ChatPublicationOptions
{
    public const string SECTION_NAME = "Chat";

    public const string DRY_RUN_ISSUE_HOST = "dry-run.devagents.local";

    public bool SimulateIssuePublication { get; set; }
}