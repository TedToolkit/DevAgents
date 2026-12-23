// -----------------------------------------------------------------------
// <copyright file="IssueAnnotation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record IssueAnnotation(int Revision, string Markdown, DateTimeOffset SavedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IssueAnnotationComment>? Comments = null)
{
    [JsonIgnore]
    public string DisplayMarkdown
    {
        get
        {
            return string.Join("\n\n", new[] { Markdown, }.Concat((Comments ?? []).Select(FormatComment))
                .Where(text => !string.IsNullOrWhiteSpace(text)));
        }
    }

    public bool HasSameContent(string markdown, IReadOnlyList<IssueAnnotationComment>? comments)
    {
        return Markdown == markdown && (Comments ?? []).SequenceEqual(comments ?? []);
    }

    public bool Equals(IssueAnnotation? other)
    {
        return other is not null && Revision == other.Revision && SavedAt == other.SavedAt
            && HasSameContent(other.Markdown, other.Comments);
    }

    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(Revision);
        hash.Add(Markdown);
        hash.Add(SavedAt);
        foreach (var comment in Comments ?? [])
        {
            hash.Add(comment);
        }

        return hash.ToHashCode();
    }

    private static string FormatComment(IssueAnnotationComment comment)
    {
        var lines = comment.Quote.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var quoted = string.Join("\n", lines.Select(line => $"> {line}"));
        return $"{quoted}\n\n{comment.Markdown}";
    }
}