// -----------------------------------------------------------------------
// <copyright file="ISystemCultureProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

namespace TedToolkit.DevAgents.Application.Appearance;

public interface ISystemCultureProvider
{
    CultureInfo CurrentUICulture { get; }
}