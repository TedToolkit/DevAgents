// -----------------------------------------------------------------------
// <copyright file="ProjectContentJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

[JsonSerializable(typeof(TaskPreparationItem))]
internal sealed partial class ProjectContentJsonContext : JsonSerializerContext;