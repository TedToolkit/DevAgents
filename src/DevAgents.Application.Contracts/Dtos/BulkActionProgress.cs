// -----------------------------------------------------------------------
// <copyright file="BulkActionProgress.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record BulkActionProgress(BulkOperation Operation, int Total, int Succeeded, int Failed, int Skipped);