// -----------------------------------------------------------------------
// <copyright file="ProjectDestination.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ProjectDestination(ProviderConnection Account, string Root, string NamespacePath, string Name,
    bool IsPrivate, string DefaultBranch, string RelativePath)
{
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
            return Path.Combine(Root, RelativePath.Replace('/', Path.DirectorySeparatorChar));
        }
    }

    public string Remote
    {
        get
        {
            return "https://" + RepositoryIdentity.ServerLabel(Account.Provider, Account.ApiBaseUri) + "/" + FullName + ".git";
        }
    }
}