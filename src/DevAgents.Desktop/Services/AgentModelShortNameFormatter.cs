// -----------------------------------------------------------------------
// <copyright file="AgentModelShortNameFormatter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;

namespace DevAgents.Desktop.Services;

internal static partial class AgentModelShortNameFormatter
{
    private static readonly HashSet<string> _leadingVendors = new(StringComparer.OrdinalIgnoreCase)
    {
        "gemini",
        "claude",
        "openai",
        "google",
        "anthropic",
        "antigravity",
        "chatgpt",
    };

    private static readonly HashSet<string> _trailingNoise = new(StringComparer.OrdinalIgnoreCase)
    {
        "preview",
        "latest",
        "exp",
        "experimental",
    };

    private static readonly HashSet<string> _genericTiers = new(StringComparer.OrdinalIgnoreCase)
    {
        "pro",
        "flash",
        "ultra",
        "nano",
        "mini",
        "lite",
        "codex",
        "spark",
        "max",
        "turbo",
    };

    public static string Format(string? modelId, string? displayName, bool isUnavailable = false)
    {
        var source = !isUnavailable && !string.IsNullOrWhiteSpace(displayName)
            ? displayName
            : modelId ?? displayName ?? "";
        var trimmed = source.Trim();
        if (trimmed.Length == 0)
        {
            return "";
        }

        var cleaned = TrailingParentheticalPattern().Replace(trimmed, "").Trim();
        if (cleaned.Length == 0)
        {
            cleaned = trimmed;
        }

        var tokens = Tokenize(cleaned);
        TrimTrailingNoise(tokens);
        StripLeadingVendors(tokens);
        NormalizeFamilyTokens(tokens);

        if (tokens.Count == 0)
        {
            return cleaned;
        }

        var formatted = new string[tokens.Count];
        for (var i = 0; i < tokens.Count; i++)
        {
            formatted[i] = FormatToken(tokens[i]);
        }

        return string.Join(' ', formatted);
    }

    private static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        var start = -1;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (char.IsWhiteSpace(ch) || ch is '_' or '-')
            {
                if (start >= 0)
                {
                    tokens.Add(text[start..i]);
                    start = -1;
                }
            }
            else if (start < 0)
            {
                start = i;
            }
        }

        if (start >= 0)
        {
            tokens.Add(text[start..]);
        }

        return tokens;
    }

    private static void TrimTrailingNoise(List<string> tokens)
    {
        while (tokens.Count > 1)
        {
            var last = tokens[^1];
            if (_trailingNoise.Contains(last)
                || (last.Length == 8 && last.All(char.IsAsciiDigit)))
            {
                tokens.RemoveAt(tokens.Count - 1);
                continue;
            }

            // Collapse trailing YYYY-MM-DD / MM-DD date suffix
            if (tokens.Count >= 3
                && tokens[^3].Length == 4 && tokens[^3].All(char.IsAsciiDigit)
                && tokens[^2].Length == 2 && tokens[^2].All(char.IsAsciiDigit)
                && tokens[^1].Length == 2 && tokens[^1].All(char.IsAsciiDigit))
            {
                tokens.RemoveRange(tokens.Count - 3, 3);
                continue;
            }

            break;
        }
    }

    private static void StripLeadingVendors(List<string> tokens)
    {
        while (tokens.Count > 1 && _leadingVendors.Contains(tokens[0]))
        {
            tokens.RemoveAt(0);
        }
    }

    private static void NormalizeFamilyTokens(List<string> tokens)
    {
        if (tokens.Count == 0)
        {
            return;
        }

        // Collapse "Claude Sonnet 4 5" -> "Sonnet 4.5" when tokenized from "claude-sonnet-4-5"
        if (tokens.Count >= 3
            && tokens[^2].Length == 1 && char.IsAsciiDigit(tokens[^2][0])
            && tokens[^1].Length == 1 && char.IsAsciiDigit(tokens[^1][0])
            && !tokens[^3].All(char.IsAsciiDigit))
        {
            tokens[^2] = $"{tokens[^2]}.{tokens[^1]}";
            tokens.RemoveAt(tokens.Count - 1);
        }

        if (string.Equals(tokens[0], "gpt", StringComparison.OrdinalIgnoreCase) && tokens.Count > 2)
        {
            tokens.RemoveAt(0);
            if (tokens.Count > 2 && string.Equals(tokens[1], "codex", StringComparison.OrdinalIgnoreCase))
            {
                tokens.RemoveAt(1);
            }
        }

        if (tokens.Count == 2
            && IsShortInteger(tokens[0])
            && !_genericTiers.Contains(tokens[1])
            && !tokens[1].All(char.IsAsciiDigit))
        {
            tokens.RemoveAt(0);
        }

        for (var i = 0; i < tokens.Count - 1; i++)
        {
            if (string.Equals(tokens[i], "flash", StringComparison.OrdinalIgnoreCase)
                && string.Equals(tokens[i + 1], "lite", StringComparison.OrdinalIgnoreCase))
            {
                tokens.RemoveAt(i);
                break;
            }
        }
    }

    private static bool IsShortInteger(string token)
    {
        return token.Length is 1 or 2 && token.All(char.IsAsciiDigit);
    }

    private static string FormatToken(string token)
    {
        if (token.Equals("gpt", StringComparison.OrdinalIgnoreCase))
        {
            return "GPT";
        }

        if (token.Any(char.IsAsciiDigit) && token.Length <= 4 && char.IsAsciiLetter(token[0]))
        {
            return token;
        }

        if (token.Any(char.IsUpper))
        {
            return token;
        }

        if (char.IsAsciiLetter(token[0]))
        {
            return char.ToUpper(token[0], CultureInfo.InvariantCulture) + token[1..];
        }

        return token;
    }

    [GeneratedRegex(@"\s*\([^)]*\)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingParentheticalPattern();
}