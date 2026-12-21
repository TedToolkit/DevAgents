// -----------------------------------------------------------------------
// <copyright file="IssueDiscussionEvidence.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text.Json;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Issues;

internal static class IssueDiscussionEvidence
{
    internal static NativeIssueDiscussion Create(TaskIssueSelection source, NativeAccount? author,
        IReadOnlyList<NativeIssueComment> comments)
    {
        var ordered = comments.OrderBy(item => item.Id).ToArray();
        var discussion = new NativeIssueDiscussion(source, ordered, null, null, author);
        var result = discussion with { Digest = Digest(discussion), };
        Validate(result, source);
        return result;
    }

    internal static NativeIssueDiscussion Unavailable(TaskIssueSelection source, NativeAccount? author, string diagnostic)
    {
        return new(source, [], null, diagnostic, author);
    }

    internal static void Validate(NativeIssueDiscussion discussion, TaskIssueSelection source)
    {
        if (discussion.Source != source
            || discussion.Comments?.Any(item => item is null || item.Id <= 0 || item.Body is null || item.CreatedAt == default
                || item.UpdatedAt < item.CreatedAt || item.Url?.IsAbsoluteUri == false) != false
            || discussion.Comments.Select(item => item.Id).Distinct().Count() != discussion.Comments.Count)
        {
            throw new InvalidDataException("The native Issue discussion is invalid.");
        }

        if (discussion.IsAvailable)
        {
            if (discussion.Digest != Digest(discussion))
            {
                throw new InvalidDataException("The native Issue discussion evidence was changed.");
            }

            return;
        }

        if (discussion.Digest is null && discussion.Comments.Count == 0 && !string.IsNullOrWhiteSpace(discussion.Diagnostic))
        {
            return;
        }

        throw new InvalidDataException("Unavailable Issue discussion cannot contain partial or unverified comments.");
    }

    private static string Digest(NativeIssueDiscussion discussion)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(discussion with { Digest = null, Diagnostic = null, },
            IssueDefinitionJsonContext.Default.NativeIssueDiscussion);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
}