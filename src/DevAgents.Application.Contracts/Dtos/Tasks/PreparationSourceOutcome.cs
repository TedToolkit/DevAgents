// -----------------------------------------------------------------------
// <copyright file="PreparationSourceOutcome.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record PreparationSourceOutcome(TaskIssueSelection Source, PreparationStatus Status, string? Diagnostic)
{
    public static PreparationSourceOutcome From(TaskPreparation request, TaskIssueSelection source)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(source);
        if (request.Status is PreparationStatus.Prepared or PreparationStatus.NeedsInput
            && request.Receipts is [.., var receipt,] && receipt.Sources.Any(item =>
                item.Source == source && item.Definition?.NoTaskRequired == true))
        {
            return new(source, PreparationStatus.NoAction, null);
        }

        if (request.Status != PreparationStatus.NeedsInput || request.Questions.Count == 0)
        {
            return new(source, request.Status, request.Diagnostic);
        }

        var question = request.Questions.FirstOrDefault(item => item.IssueId == source.IssueId);
        return question is null
            ? new(source, PreparationStatus.Prepared, null)
            : new(source, PreparationStatus.NeedsInput, question.Question);
    }
}