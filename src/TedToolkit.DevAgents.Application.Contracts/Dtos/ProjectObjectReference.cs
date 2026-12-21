// -----------------------------------------------------------------------
// <copyright file="ProjectObjectReference.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

/// <summary>A typed object reference within an explicitly selected Project.</summary>
public readonly record struct ProjectObjectReference
{
    public ProjectObjectReference(ProjectObjectKind kind, int number)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(number);
        _ = Prefix(kind);
        Kind = kind;
        Number = number;
    }

    public ProjectObjectKind Kind { get; }

    public int Number { get; }

    public static bool TryParse(string? value, out ProjectObjectReference reference)
    {
        reference = default;
        if (value is null || value.Length < 2 || value[1] is < '1' or > '9' || value.AsSpan(1).ContainsAnyExceptInRange('0', '9'))
        {
            return false;
        }

        ProjectObjectKind? kind = value[0] switch
        {
            '#' => ProjectObjectKind.Issue,
            '&' => ProjectObjectKind.Task,
            '!' => ProjectObjectKind.Review,
            _ => null,
        };
        if (kind is null || !int.TryParse(value.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }

        reference = new(kind.Value, number);
        return true;
    }

    public override string ToString()
    {
        return string.Create(CultureInfo.InvariantCulture, $"{Prefix(Kind)}{Number}");
    }

    private static char Prefix(ProjectObjectKind kind)
    {
        return kind switch
        {
            ProjectObjectKind.Issue => '#',
            ProjectObjectKind.Task => '&',
            ProjectObjectKind.Review => '!',
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown Project object kind."),
        };
    }
}