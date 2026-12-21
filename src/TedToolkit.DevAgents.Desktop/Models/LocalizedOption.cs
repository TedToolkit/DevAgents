// -----------------------------------------------------------------------
// <copyright file="LocalizedOption.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record LocalizedOption<T>(T Value, string Label)
{
    public override string ToString()
    {
        return Label;
    }
}