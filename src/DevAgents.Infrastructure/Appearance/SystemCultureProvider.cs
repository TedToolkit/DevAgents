// -----------------------------------------------------------------------
// <copyright file="SystemCultureProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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