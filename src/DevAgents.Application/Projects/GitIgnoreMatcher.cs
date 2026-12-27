// -----------------------------------------------------------------------
// <copyright file="GitIgnoreMatcher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DevAgents.Application.Projects;

public static class GitIgnoreMatcher
{
    public const int LAYER0_ENTRY_CAP = 50;

    private const int MAX_REGEX_CACHE_ENTRIES = 2048;

    private static readonly ConcurrentDictionary<string, Regex> _regexCache = new(StringComparer.Ordinal);

    private sealed record CompiledRule(
        string RawLine,
        bool Negated,
        bool DirectoryOnly,
        bool IsLiteral,
        Regex Pattern);

    public static GitIgnoreMatchResult Match(IReadOnlyList<string> candidatePaths, IReadOnlyList<string> rules)
    {
        ArgumentNullException.ThrowIfNull(candidatePaths);
        ArgumentNullException.ThrowIfNull(rules);

        var warnings = new List<string>();
        var compiled = new List<CompiledRule>();
        foreach (var raw in rules)
        {
            if (raw is null)
            {
                continue;
            }

            if (TryCompileRule(raw, out var rule, out var warning))
            {
                if (rule is not null)
                {
                    compiled.Add(rule);
                }
            }
            else if (warning is not null)
            {
                warnings.Add(warning);
            }
        }

        if (compiled.Count == 0)
        {
            return new([], warnings);
        }

        var matched = new List<string>();
        var literalHitCounts = new int[compiled.Count];
        foreach (var candidate in candidatePaths)
        {
            var normalized = NormalizeCandidatePath(candidate);
            if (normalized is null)
            {
                continue;
            }

            var included = false;
            for (var i = 0; i < compiled.Count; i++)
            {
                var rule = compiled[i];
                if (MatchesRule(normalized, rule))
                {
                    included = !rule.Negated;
                    literalHitCounts[i]++;
                }
            }

            if (included)
            {
                matched.Add(normalized);
            }
        }

        for (var i = 0; i < compiled.Count; i++)
        {
            var rule = compiled[i];
            if (rule.IsLiteral && !rule.Negated && literalHitCounts[i] == 0)
            {
                warnings.Add(string.Create(CultureInfo.InvariantCulture,
                    $"Pattern '{rule.RawLine.Trim()}' matched no files at the target revision."));
            }
        }

        if (matched.Count > LAYER0_ENTRY_CAP)
        {
            warnings.Add(string.Create(CultureInfo.InvariantCulture,
                $"Matched {matched.Count} files; Layer 0 Context Map shows the first {LAYER0_ENTRY_CAP}."));
        }

        return new(matched, warnings);
    }

    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var normalized = path.Trim().Replace('\\', '/');
        if (normalized.StartsWith('/', StringComparison.Ordinal) || HasDrivePrefix(normalized) || HasControlCharacters(normalized))
        {
            return false;
        }

        var segments = normalized.Split('/');
        return segments.All(segment => segment is not ("" or "." or ".."));
    }

    private static string? NormalizeCandidatePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var normalized = path.Trim().Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrEmpty(normalized) || HasDrivePrefix(normalized) || HasControlCharacters(normalized))
        {
            return null;
        }

        var segments = normalized.Split('/');
        return segments.Any(segment => segment is "" or "." or "..") ? null : normalized;
    }

    private static bool TryCompileRule(string rawLine, out CompiledRule? rule, out string? warning)
    {
        rule = null;
        warning = null;

        if (HasControlCharacters(rawLine))
        {
            warning = $"Ignored rule with control characters: '{rawLine}'.";
            return false;
        }

        var line = TrimUnescapedTrailingSpaces(rawLine);
        if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#', StringComparison.Ordinal))
        {
            return true;
        }

        var negated = false;
        if (line.StartsWith('!', StringComparison.Ordinal))
        {
            negated = true;
            line = line[1..];
        }

        if (line.StartsWith("\\#", StringComparison.Ordinal) || line.StartsWith("\\!", StringComparison.Ordinal))
        {
            line = line[1..];
        }

        line = line.Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(line))
        {
            warning = $"Ignored empty rule '{rawLine}'.";
            return false;
        }

        if (HasDrivePrefix(line) || line.Split('/').Any(segment => segment == ".."))
        {
            warning = $"Rejected unsafe path pattern '{rawLine.Trim()}'.";
            return false;
        }

        var directoryOnly = line.EndsWith('/', StringComparison.Ordinal);
        if (directoryOnly)
        {
            line = line.TrimEnd('/');
            if (string.IsNullOrEmpty(line))
            {
                warning = $"Rejected root-only pattern '{rawLine.Trim()}'.";
                return false;
            }
        }

        var anchored = line.StartsWith('/', StringComparison.Ordinal);
        if (anchored)
        {
            line = line.TrimStart('/');
        }

        var hasInternalSlash = anchored || line.Contains('/', StringComparison.Ordinal);
        var isLiteral = !directoryOnly
            && !line.Contains('*', StringComparison.Ordinal)
            && !line.Contains('?', StringComparison.Ordinal)
            && !line.Contains('[', StringComparison.Ordinal);

        var regexText = BuildRegexPattern(line, hasInternalSlash, directoryOnly);
        if (_regexCache.Count > MAX_REGEX_CACHE_ENTRIES)
        {
            _regexCache.Clear();
        }

        var regex = _regexCache.GetOrAdd(regexText,
            static pattern => new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Compiled));
        rule = new(rawLine, negated, directoryOnly, isLiteral, regex);
        return true;
    }

    private static bool MatchesRule(string normalizedPath, CompiledRule rule)
    {
        return rule.Pattern.IsMatch(normalizedPath);
    }

    private static string BuildRegexPattern(string pattern, bool anchoredToRoot, bool directoryOnly)
    {
        var segments = pattern.Split('/');
        var sb = new StringBuilder();
        sb.Append('^');
        if (!anchoredToRoot)
        {
            sb.Append("(?:.+/)?");
        }

        AppendSegmentsRegex(sb, segments);

        sb.Append(directoryOnly ? "/.+" : "(?:/.+)?").Append('$');
        return sb.ToString();
    }

    private static void AppendSegmentsRegex(StringBuilder sb, string[] segments)
    {
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var isLast = i == segments.Length - 1;
            if (segment == "**")
            {
                sb.Append(segments.Length == 1 || isLast ? ".+" : "(?:.+/)?");
                continue;
            }

            AppendWildcardSegment(sb, segment);
            if (!isLast)
            {
                sb.Append('/');
            }
        }
    }

    private static void AppendWildcardSegment(StringBuilder sb, string segment)
    {
        for (var i = 0; i < segment.Length; i++)
        {
            var ch = segment[i];
            switch (ch)
            {
                case '*':
                    sb.Append("[^/]*");
                    break;

                case '?':
                    sb.Append("[^/]");
                    break;

                case '[':
                    AppendCharacterClass(sb, segment, ref i);
                    break;

                default:
                    sb.Append(Regex.Escape(ch.ToString()));
                    break;
            }
        }
    }

    private static void AppendCharacterClass(StringBuilder sb, string segment, ref int index)
    {
        var close = segment.IndexOf(']', index + 1, StringComparison.Ordinal);
        if (close <= index + 1)
        {
            sb.Append("\\[");
            return;
        }

        var inner = segment[(index + 1)..close];
        if (inner.StartsWith('!', StringComparison.Ordinal) || inner.StartsWith('^', StringComparison.Ordinal))
        {
            sb.Append("[^").Append(EscapeCharClass(inner[1..])).Append(']');
        }
        else
        {
            sb.Append('[').Append(EscapeCharClass(inner)).Append(']');
        }

        index = close;
    }

    private static string EscapeCharClass(string inner)
    {
        var sb = new StringBuilder(inner.Length);
        foreach (var ch in inner)
        {
            if (ch is '\\' or ']')
            {
                sb.Append('\\');
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    private static string TrimUnescapedTrailingSpaces(string input)
    {
        var end = input.Length;
        while (end > 0 && input[end - 1] is ' ' or '\t')
        {
            if (end >= 2 && input[end - 2] == '\\')
            {
                return input[..(end - 2)] + input[end - 1];
            }

            end--;
        }

        return input[..end];
    }

    private static bool HasDrivePrefix(string value)
    {
        return value.Length >= 2 && char.IsAsciiLetter(value[0]) && value[1] == ':';
    }

    private static bool HasControlCharacters(string value)
    {
        foreach (var ch in value)
        {
            if (char.IsControl(ch) && ch != '\t')
            {
                return true;
            }
        }

        return false;
    }
}