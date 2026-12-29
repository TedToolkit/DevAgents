// -----------------------------------------------------------------------
// <copyright file="SampleDesktop.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Appearance;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.Samples;

internal sealed class SampleDesktop : IAppearancePreferenceStore, ISystemCultureProvider
{
    private AppearancePreference _preference = new();

    public CultureInfo CurrentUICulture
    {
        get
        {
            return CultureInfo.CurrentUICulture;
        }
    }

    public static ServiceProvider Create()
    {
        // Only compose the presentation module. Production discovery, credentials, storage and workers stay out.
        var services = new ServiceCollection();
        services.AddLogging(DevAgentsComposition.ConfigureLogging);
        services.AddDevAgentsDesktopModule();
        services.AddSingleton<IAppearanceService>(_ =>
        {
            var settings = new SampleDesktop();
            return new AppearanceService(settings, settings);
        });
        services.AddSingleton<IRuntimeService, SampleRuntime>();
        services.AddSingleton<IChatService, SampleChat>();
        services.AddSingleton<SampleWorkspace>();
        services.AddSingleton<IWorkspaceService>(provider => provider.GetRequiredService<SampleWorkspace>());
        services.AddSingleton<ITaskService>(provider => provider.GetRequiredService<SampleWorkspace>());
        return services.BuildServiceProvider(new ServiceProviderOptions() { ValidateOnBuild = true, ValidateScopes = true, });
    }

    public AppearancePreference Read()
    {
        return _preference;
    }

    public void Write(AppearancePreference preference)
    {
        _preference = preference;
    }
}