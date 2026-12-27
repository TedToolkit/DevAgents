// -----------------------------------------------------------------------
// <copyright file="PreparationClarification.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record PreparationClarification(Guid MessageId, string Guidance, DateTimeOffset At,
    IReadOnlyList<PreparationQuestion> Questions);