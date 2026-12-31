// -----------------------------------------------------------------------
// <copyright file="ImGuiDesktop.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.ImGui;

public static class ImGuiDesktop
{
    public static IServiceCollection AddImGuiDesktop(this IServiceCollection services)
    {
        return services.AddSingleton<RenderScheduler>()
            .AddSingleton<UiJobs>()
            .AddSingleton<SdlWindowChrome>()
            .AddSingleton<DesktopWindow>()
            .AddSingleton<Widgets>()
            .AddSingleton<Navigation>()
            .AddSingleton<WorkspaceModel>()
            .AddSingleton<WorkSummary>()
            .AddSingleton<ActivityTicker>()
            .AddSingleton<WorkspaceFooter>()
            .AddSingleton<ChatModel>()
            .AddSingleton<WorkspaceShell>()
            .AddSingleton<WorkspaceBrowser>()
            .AddSingleton<IssuesPage>()
            .AddSingleton<TasksPage>()
            .AddSingleton<ReviewsPage>()
            .AddSingleton<ProjectSettings>()
            .AddSingleton<Preferences>()
            .AddSingleton<ChatPane>()
            .AddSingleton<ProjectPlanner>()
            .AddSingleton<DesktopSession>();
    }

    public static void Run(IServiceProvider services, ISingleInstanceLease? lease = null, string? capture = null)
    {
        services.GetRequiredService<DesktopSession>().Run(lease, capture);
    }
}