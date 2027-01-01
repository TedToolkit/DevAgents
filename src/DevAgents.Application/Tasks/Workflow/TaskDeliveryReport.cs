// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryReport.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal sealed record TaskDeliveryReport(
    double TotalSeconds, string Body, int? Files = null, int? Insertions = null, int? Deletions = null)
{
    private static readonly Regex _filesChangedRegex = new(
        @"(\d+)\s+files?\s+changed", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex _insertionsRegex = new(
        @"(\d+)\s+insertions?\(\+\)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex _deletionsRegex = new(
        @"(\d+)\s+deletions?\(-\)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static TaskDeliveryReport FromRecord(TaskDeliveryRecord delivery)
    {
        return new(delivery.TotalDurationSeconds, delivery.SummaryMarkdown ?? "",
            delivery.DiffFilesChanged, delivery.DiffInsertions, delivery.DiffDeletions);
    }

    public static TaskDeliveryReport FromDiff(double totalSeconds, string body, string? diffStat)
    {
        if (string.IsNullOrWhiteSpace(diffStat))
        {
            return new(totalSeconds, body);
        }

        var filesMatch = _filesChangedRegex.Match(diffStat);
        if (!filesMatch.Success)
        {
            return new(totalSeconds, body);
        }

        var insMatch = _insertionsRegex.Match(diffStat);
        var delMatch = _deletionsRegex.Match(diffStat);
        return new(totalSeconds, body,
            int.Parse(filesMatch.Groups[1].Value, CultureInfo.InvariantCulture),
            insMatch.Success ? int.Parse(insMatch.Groups[1].Value, CultureInfo.InvariantCulture) : 0,
            delMatch.Success ? int.Parse(delMatch.Groups[1].Value, CultureInfo.InvariantCulture) : 0);
    }

    public TaskDeliveryRecord ApplyTo(TaskDeliveryRecord record, PreparedTask task, string statusSummary)
    {
        return record with
        {
            TotalDurationSeconds = TotalSeconds,
            SummaryMarkdown = Body,
            DiffFilesChanged = Files,
            DiffInsertions = Insertions,
            DiffDeletions = Deletions,
            StatusMessage = statusSummary,
            DeliveryTakeaway = BuildTakeaway(task, statusSummary),
        };
    }

    private string BuildTakeaway(PreparedTask task, string statusSummary)
    {
        var diffNote = Files is > 0
            ? $" ({Files} file(s), +{Insertions ?? 0} / -{Deletions ?? 0})"
            : "";
        var objective = string.IsNullOrWhiteSpace(task.Current.Objective)
            ? task.Current.Title
            : task.Current.Objective.Trim();
        if (objective.Length > 220)
        {
            objective = objective[..217].TrimEnd() + "...";
        }

        return $"{statusSummary}{diffNote} — {objective}";
    }
}