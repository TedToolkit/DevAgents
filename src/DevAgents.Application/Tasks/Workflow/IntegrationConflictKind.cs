// -----------------------------------------------------------------------
// <copyright file="IntegrationConflictKind.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

internal enum IntegrationConflictKind
{
    None = 0,

    GitTextConflict = 1,

    PostRebaseVerificationFailed = 2,

    RemoteChecksFailed = 3,
}