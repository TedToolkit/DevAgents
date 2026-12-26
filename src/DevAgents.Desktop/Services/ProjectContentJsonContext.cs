// -----------------------------------------------------------------------
// <copyright file="ProjectContentJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

[JsonSerializable(typeof(TaskOverview))]
[JsonSerializable(typeof(TaskPreparationItem))]
[JsonSerializable(typeof(ManagedReview))]
internal sealed partial class ProjectContentJsonContext : JsonSerializerContext;