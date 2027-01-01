// -----------------------------------------------------------------------
// <copyright file="SampleDesktop.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Notifications;
using DevAgents.Application.Projects;
using DevAgents.Application.Reviews;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DevAgents.Samples;

internal static class SampleDesktop
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The desktop service provider owns the sample session and disposes it at shutdown.")]
    public static ServiceProvider Create(Action<IServiceCollection>? configure = null, string? directory = null)
    {
        var samples = new SampleWorkspace(directory ?? Path.Combine(AppContext.BaseDirectory, "samples", "desktop"));
        var settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "Debug");
        var provider = DevAgentsComposition.CreateDefault(settings, services =>
        {
            // Use the normal desktop graph. Only local project inputs and remote side effects need stand-ins.
            services.RemoveAll<ISingleInstanceCoordinator>();
            services.RemoveAll<IApplicationUpdateService>();
            services.RemoveAll<IGitHubDeviceAuthClient>();
            services.RemoveAll<IHostCredentialStore>();
            services.RemoveAll<IGitCheckoutInspector>();
            services.RemoveAll<IProjectProvider>();
            services.RemoveAll<IPlatformIssuePublisher>();
            services.RemoveAll<IReviewProviderClient>();
            services.RemoveAll<ITaskDeliveryPublisher>();
            services.RemoveAll<INotificationChannel>();
            services.AddDebugDesktopStorage(samples.Session.FullName);
            services.AddSingleton(_ => samples);
            services.AddSingleton(_ => samples.TrialTarget!);
            services.AddSingleton<IHostCredentialStore>(samples);
            services.AddSingleton<IProjectProvider>(samples);
            services.AddSingleton<IGitCheckoutInspector>(samples);
            configure?.Invoke(services);
        });
        try
        {
            provider.GetRequiredService<SampleWorkspace>().OpenAsync(provider).GetAwaiter().GetResult();
            return provider;
        }
        catch
        {
            provider.Dispose();
            throw;
        }
    }
}