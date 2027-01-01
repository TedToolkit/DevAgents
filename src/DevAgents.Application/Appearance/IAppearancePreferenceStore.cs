// -----------------------------------------------------------------------
// <copyright file="IAppearancePreferenceStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Appearance;

public interface IAppearancePreferenceStore
{
    AppearancePreference Read();

    void Write(AppearancePreference preference);
}