// -----------------------------------------------------------------------
// <copyright file="DiagnosticTextSanitizer.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.RegularExpressions;

namespace DevAgents.Application.Diagnostics;

public static partial class DiagnosticTextSanitizer
{
    private const int DEFAULT_MAX_LENGTH = 65_536;

    private const string REDACTED = "[REDACTED]";

    public static string Sanitize(string? text, int maxLength = DEFAULT_MAX_LENGTH)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var sanitized = BearerTokenRegex().Replace(text, "$1" + REDACTED);
        sanitized = AuthorizationHeaderRegex().Replace(sanitized, "$1" + REDACTED);
        sanitized = SecretPrefixRegex().Replace(sanitized, REDACTED);
        sanitized = KeyValueSecretRegex().Replace(sanitized, "$1" + REDACTED);

        if (maxLength > 0 && sanitized.Length > maxLength)
        {
            return string.Concat(
                sanitized.AsSpan(0, maxLength),
                $"\n... [truncated: original {sanitized.Length} chars]");
        }

        return sanitized;
    }

    [GeneratedRegex(@"(?i)(Bearer\s+)[A-Za-z0-9\-._~+/]+=*")]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"(?i)(Authorization\s*:\s*(?:Basic|Token|Bearer)\s+)[^\r\n""']+")]
    private static partial Regex AuthorizationHeaderRegex();

    [GeneratedRegex(
        @"\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{10,}"
        + @"|\bgithub_pat_[A-Za-z0-9_]{16,}"
        + @"|\bglpat-[A-Za-z0-9\-_]{10,}"
        + @"|\bsk-(?:proj-|ant-)?[A-Za-z0-9\-_]{16,}")]
    private static partial Regex SecretPrefixRegex();

    [GeneratedRegex(
        @"(?i)((?:access_token|refresh_token|client_secret|api_key|apikey|password|token)\s*[=:]\s*[""']?)[^""'\s\r\n&;,]+")]
    private static partial Regex KeyValueSecretRegex();
}