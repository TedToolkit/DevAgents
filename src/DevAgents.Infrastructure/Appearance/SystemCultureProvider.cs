// -----------------------------------------------------------------------
// <copyright file="SystemCultureProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Appearance;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Appearance;

[Singleton<ISystemCultureProvider>]
internal sealed class SystemCultureProvider : ISystemCultureProvider
{
    public CultureInfo CurrentUICulture
    {
        get
        {
            return CultureInfo.CurrentUICulture;
        }
    }
}