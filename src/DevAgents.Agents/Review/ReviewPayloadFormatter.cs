// -----------------------------------------------------------------------
// <copyright file="ReviewPayloadFormatter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

namespace DevAgents.Agents.Review;

public static class ReviewPayloadFormatter
{
    public static string FormatFindingsMarkdown(TaskReviewPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(payload.Summary))
        {
            sb.AppendLine(payload.Summary.Trim());
        }

        if (payload.Findings is { Count: > 0, })
        {
            if (sb.Length > 0)
            {
                sb.AppendLine();
            }

            foreach (var finding in payload.Findings)
            {
                var location = string.IsNullOrWhiteSpace(finding.FilePath) ? "General" : finding.FilePath.Trim();
                if (!string.IsNullOrWhiteSpace(finding.FilePath) && finding.StartLine is { } start and > 0)
                {
                    location = finding.EndLine is { } end && end > start
                        ? string.Create(CultureInfo.InvariantCulture, $"{location}:{start}-{end}")
                        : string.Create(CultureInfo.InvariantCulture, $"{location}:{start}");
                }

                var category = string.IsNullOrWhiteSpace(finding.Category) ? "CodeDefect" : finding.Category.Trim();
                var headline = string.IsNullOrWhiteSpace(finding.Title) ? "" : $"{finding.Title.Trim()} — ";
                sb.AppendLine(CultureInfo.InvariantCulture,
                    $"- [{finding.Severity} · {category}] `{location}`: {headline}{finding.Summary.Trim()}");
                if (!string.IsNullOrWhiteSpace(finding.SuggestedFix))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  - Fix: `{finding.SuggestedFix.Trim()}`");
                }
            }
        }

        var missing = payload.MissingItems
            ?.Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (missing is { Length: > 0, })
        {
            if (sb.Length > 0)
            {
                sb.AppendLine();
            }

            sb.AppendLine("### Missing / Incomplete Items");
            foreach (var item in missing)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {item}");
            }
        }

        return sb.Length > 0 ? sb.ToString().TrimEnd() : "No findings reported.";
    }
}