// -----------------------------------------------------------------------
// <copyright file="ISystemCultureProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

namespace DevAgents.Application.Appearance;

public interface ISystemCultureProvider
{
    CultureInfo CurrentUICulture { get; }
}