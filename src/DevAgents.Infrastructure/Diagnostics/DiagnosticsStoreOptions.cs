// -----------------------------------------------------------------------
// <copyright file="DiagnosticsStoreOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Diagnostics;

public sealed record DiagnosticsStoreOptions(
    string LogsDirectory,
    string DiagnosticsDirectory,
    string ApplicationVersion);