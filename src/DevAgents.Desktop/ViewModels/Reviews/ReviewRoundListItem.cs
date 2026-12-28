// -----------------------------------------------------------------------
// <copyright file="ReviewRoundListItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed record ReviewRoundListItem(
    ReviewRound Round,
    bool IsSelected)
{
    public int RoundNumber
    {
        get
        {
            return Round.RoundNumber;
        }
    }

    public string Label
    {
        get
        {
            return string.Create(CultureInfo.InvariantCulture, $"r{Round.RoundNumber}");
        }
    }

    public string ShortHeadSha
    {
        get
        {
            return Round.HeadSha.Length > 8 ? Round.HeadSha[..8] : Round.HeadSha;
        }
    }

    public string SummaryLine
    {
        get
        {
            var findings = Round.Findings.Count;
            var threads = Round.ThreadEvaluations.Count;
            return Round.Receipt is { } receipt
                ? string.Create(CultureInfo.InvariantCulture,
                    $"{Round.Stage} · {receipt.Verdict} · {receipt.PublishedFindingCount} comment(s), {receipt.ResolvedThreadCount} resolved")
                : string.Create(CultureInfo.InvariantCulture,
                    $"{Round.Stage} · {findings} finding(s), {threads} open thread(s)");
        }
    }
}