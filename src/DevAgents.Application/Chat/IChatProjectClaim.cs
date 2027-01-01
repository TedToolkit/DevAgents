// -----------------------------------------------------------------------
// <copyright file="IChatProjectClaim.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Chat;

public interface IChatProjectClaim : IAsyncDisposable
{
    ChatProjectData Data { get; }

    Task WriteAsync(ChatProjectData data, CancellationToken cancellationToken);
}