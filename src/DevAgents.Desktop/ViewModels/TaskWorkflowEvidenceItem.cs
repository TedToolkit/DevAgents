// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowEvidenceItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed class TaskWorkflowEvidenceItem(TaskWorkflowEvidence evidence)
{
    public string KindLabel { get; } = evidence.Kind switch
    {
        TaskWorkflowEvidenceKind.Verified => Localization.Tasks.EvidenceVerified,
        TaskWorkflowEvidenceKind.Assessed => Localization.Tasks.EvidenceAssessed,
        _ => evidence.Kind.ToString(),
    };

    public string Summary { get; } = evidence.Summary.Trim();

    public string ReferenceText { get; } = FormatMeaningfulReference(evidence.ArtifactReference);

    public bool HasReference
    {
        get
        {
            return !string.IsNullOrEmpty(ReferenceText);
        }
    }

    internal static string FormatMeaningfulReference(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return "";
        }

        var trimmed = reference.Trim();
        if (trimmed.Equals("manual-draft", StringComparison.OrdinalIgnoreCase)
            || Guid.TryParse(trimmed, out _)
            || trimmed.StartsWith("validation-r", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("frame-", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("no-changes-", StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        return trimmed.Length == 40 && trimmed.All(Uri.IsHexDigit)
            ? trimmed[..8]
            : trimmed;
    }
}