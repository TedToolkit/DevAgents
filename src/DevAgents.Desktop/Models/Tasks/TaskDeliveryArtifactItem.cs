// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryArtifactItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record TaskDeliveryArtifactItem(
    TaskDeliveryArtifactEntry Entry,
    string FullPath,
    bool IsAvailable)
{
    public string Name
    {
        get
        {
            return Path.GetFileName(RelativePath);
        }
    }

    public string RelativePath
    {
        get
        {
            return Entry.RelativePath.Replace('\\', '/');
        }
    }

    public string SizeText
    {
        get
        {
            return FormatBytes(Entry.SizeBytes);
        }
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
        }

        if (bytes < 1024L * 1024L)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024d:0.#} KB");
        }

        if (bytes < 1024L * 1024L * 1024L)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024d * 1024d):0.#} MB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024d * 1024d * 1024d):0.##} GB");
    }
}