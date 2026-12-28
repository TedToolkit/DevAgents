// -----------------------------------------------------------------------
// <copyright file="ProjectLaunchPlan.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ProjectLaunchPlan(
    ProviderConnection Account,
    string Root,
    string NamespacePath,
    string Name,
    bool IsPrivate,
    string Brief,
    IReadOnlyDictionary<string, string> Files,
    Guid OperationId = default,
    DateTimeOffset? ApprovedAt = null,
    long? RepositoryId = null,
    bool Published = false,
    string? ApprovedRevision = null)
{
    public string CreationMarker
    {
        get
        {
            return "Created by DevAgents · " + OperationId.ToString("N");
        }
    }

    public string FullName
    {
        get
        {
            return NamespacePath + "/" + Name;
        }
    }

    public string Checkout
    {
        get
        {
            return Path.Combine(Root, Name);
        }
    }
}