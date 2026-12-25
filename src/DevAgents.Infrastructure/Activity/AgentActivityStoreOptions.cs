// -----------------------------------------------------------------------
// <copyright file="AgentActivityStoreOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Activity;

/// <summary>Configures the installation-local path for the Agent activity broadcast log.</summary>
/// <param name="Path"></param>
public sealed record AgentActivityStoreOptions(string Path);