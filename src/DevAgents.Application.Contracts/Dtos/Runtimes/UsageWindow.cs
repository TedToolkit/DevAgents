// -----------------------------------------------------------------------
// <copyright file="UsageWindow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record UsageWindow(string Bucket, string Name, double? UsedPercent, int? DurationMinutes, DateTimeOffset? ResetsAt);