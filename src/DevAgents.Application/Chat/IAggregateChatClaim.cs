// -----------------------------------------------------------------------
// <copyright file="IAggregateChatClaim.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Chat;

public interface IAggregateChatClaim : IAsyncDisposable
{
    AggregateChatHistory Data { get; }

    Task WriteAsync(AggregateChatHistory history, CancellationToken cancellationToken);
}