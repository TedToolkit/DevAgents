// -----------------------------------------------------------------------
// <copyright file="LanguageComplianceEvaluator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.RegularExpressions;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Evaluators;

public static partial class LanguageComplianceEvaluator
{
    public static AgentEvalCheck Evaluate(TaskDefinition definition, ResolvedOutputLanguage expectedLanguage)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(expectedLanguage);

        var samples = CollectHumanFields(definition);
        var stripped = StripCodeAndUrls(string.Join(" ", samples));
        if (string.IsNullOrWhiteSpace(stripped))
        {
            return new("LanguageCompliance", false, 0.0, "No natural-language text found in TaskDefinition.");
        }

        var tag = expectedLanguage.CultureTag;
        if (tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            var cjk = CountMatches(stripped, CjkPattern());
            var latinLetters = CountMatches(stripped, LatinLetterPattern());
            var total = cjk + latinLetters;
            var ratio = total == 0 ? 0.0 : (double)cjk / total;
            var passed = cjk >= 6 && ratio >= 0.35;
            return new("LanguageCompliance", passed, ratio,
                $"Expected {tag}; observed CJK={cjk}, Latin={latinLetters} (ratio={ratio:P0}).");
        }

        if (tag.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
        {
            var kana = CountMatches(stripped, JapaneseKanaPattern());
            var cjk = CountMatches(stripped, CjkPattern());
            var latinLetters = CountMatches(stripped, LatinLetterPattern());
            var total = kana + cjk + latinLetters;
            var ratio = total == 0 ? 0.0 : (double)(kana + cjk) / total;
            var passed = kana >= 2 && ratio >= 0.30;
            return new("LanguageCompliance", passed, ratio,
                $"Expected {tag}; observed Kana={kana}, CJK={cjk}, Latin={latinLetters} (ratio={ratio:P0}).");
        }

        if (tag.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
        {
            var cyrillic = CountMatches(stripped, CyrillicPattern());
            var latinLetters = CountMatches(stripped, LatinLetterPattern());
            var total = cyrillic + latinLetters;
            var ratio = total == 0 ? 0.0 : (double)cyrillic / total;
            var passed = cyrillic >= 6 && ratio >= 0.45;
            return new("LanguageCompliance", passed, ratio,
                $"Expected {tag}; observed Cyrillic={cyrillic}, Latin={latinLetters} (ratio={ratio:P0}).");
        }

        var nonLatin = CountMatches(stripped, CjkPattern()) + CountMatches(stripped, JapaneseKanaPattern())
            + CountMatches(stripped, CyrillicPattern());
        var latin = CountMatches(stripped, LatinLetterPattern());
        var latinTotal = latin + nonLatin;
        var latinRatio = latinTotal == 0 ? 0.0 : (double)latin / latinTotal;
        var latinPassed = latin >= 8 && latinRatio >= 0.85;
        return new("LanguageCompliance", latinPassed, latinRatio,
            $"Expected {tag}; observed Latin={latin}, NonLatin={nonLatin} (ratio={latinRatio:P0}).");
    }

    private static IEnumerable<string> CollectHumanFields(TaskDefinition definition)
    {
        yield return definition.Title;
        yield return definition.Objective;
        yield return definition.Context;
        yield return definition.Deliverable;
        foreach (var item in definition.Scope)
        {
            yield return item;
        }

        foreach (var item in definition.Constraints)
        {
            yield return item;
        }

        foreach (var criterion in definition.AcceptanceCriteria)
        {
            yield return criterion.Outcome;
            yield return criterion.Proof;
        }

        if (definition.ConfirmationItems is not null)
        {
            foreach (var item in definition.ConfirmationItems)
            {
                yield return item.Question;
                if (!string.IsNullOrWhiteSpace(item.DefaultAssumption))
                {
                    yield return item.DefaultAssumption;
                }

                if (!string.IsNullOrWhiteSpace(item.Alternative))
                {
                    yield return item.Alternative;
                }
            }
        }
    }

    private static string StripCodeAndUrls(string text)
    {
        var withoutUrls = UrlPattern().Replace(text, " ");
        return BacktickPattern().Replace(withoutUrls, " ");
    }

    private static int CountMatches(string text, Regex pattern)
    {
        return pattern.Count(text);
    }

    [GeneratedRegex(@"https?://\S+", RegexOptions.CultureInvariant)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"`[^`]+`", RegexOptions.CultureInvariant)]
    private static partial Regex BacktickPattern();

    [GeneratedRegex(@"[\p{IsCJKUnifiedIdeographs}]", RegexOptions.CultureInvariant)]
    private static partial Regex CjkPattern();

    [GeneratedRegex(@"[\p{IsHiragana}\p{IsKatakana}]", RegexOptions.CultureInvariant)]
    private static partial Regex JapaneseKanaPattern();

    [GeneratedRegex(@"[\p{IsCyrillic}]", RegexOptions.CultureInvariant)]
    private static partial Regex CyrillicPattern();

    [GeneratedRegex(@"[A-Za-zÀ-ÖØ-öø-ÿ]", RegexOptions.CultureInvariant)]
    private static partial Regex LatinLetterPattern();
}