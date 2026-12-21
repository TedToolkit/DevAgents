// -----------------------------------------------------------------------
// <copyright file="AppearanceFixture.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using TedToolkit.DevAgents.Application.Appearance;
using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Tests;

internal sealed class AppearanceFixture(string culture = "en-US") : IAppearancePreferenceStore, ISystemCultureProvider
{
    public AppearancePreference Stored { get; set; } = new();

    public Exception? ReadException { get; set; }

    public Exception? WriteException { get; set; }

    public CultureInfo CurrentUICulture { get; set; } = CultureInfo.GetCultureInfo(culture);

    public AppearancePreference Read()
    {
        return ReadException is not null ? throw ReadException : Stored;
    }

    public void Write(AppearancePreference preference)
    {
        if (WriteException is not null)
        {
            throw WriteException;
        }

        Stored = preference;
    }

    public AppearanceService CreateService()
    {
        return new(this, this);
    }
}