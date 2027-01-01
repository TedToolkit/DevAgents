// -----------------------------------------------------------------------
// <copyright file="Location.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Models;

internal sealed record Location(RepositoryIdentity? Project = null, ChatTabKind Tab = ChatTabKind.Issues,
    long? Item = null, Guid? Preparation = null, bool Home = false, AggregateChatScope? Group = null)
{
    public Location List
    {
        get
        {
            return this with { Item = null, Preparation = null, };
        }
    }

    public bool Detail
    {
        get
        {
            return Item.HasValue || Preparation.HasValue;
        }
    }
}