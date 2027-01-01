// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.ScopeSettings.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    public bool IsScopeSettingsReady
    {
        get
        {
            return ScopeSettings.IsScopeSettingsReady;
        }

        set
        {
            ScopeSettings.IsScopeSettingsReady = value;
        }
    }

    public bool CanChangeScopeSettings
    {
        get
        {
            return ScopeSettings.CanChangeScopeSettings;
        }
    }

    public bool InheritInterval
    {
        get
        {
            return ScopeSettings.InheritInterval;
        }

        set
        {
            ScopeSettings.InheritInterval = value;
        }
    }

    public bool InheritDefaultIssueQuery
    {
        get
        {
            return ScopeSettings.InheritDefaultIssueQuery;
        }

        set
        {
            ScopeSettings.InheritDefaultIssueQuery = value;
        }
    }

    public bool InheritDefaultReviewQuery
    {
        get
        {
            return ScopeSettings.InheritDefaultReviewQuery;
        }

        set
        {
            ScopeSettings.InheritDefaultReviewQuery = value;
        }
    }

    public bool InheritDefaultDeliveryMode
    {
        get
        {
            return ScopeSettings.InheritDefaultDeliveryMode;
        }

        set
        {
            ScopeSettings.InheritDefaultDeliveryMode = value;
        }
    }

    public bool InheritRequireDeliveryApproval
    {
        get
        {
            return ScopeSettings.InheritRequireDeliveryApproval;
        }

        set
        {
            ScopeSettings.InheritRequireDeliveryApproval = value;
        }
    }

    public bool InheritDeleteRemoteBranchAfterMerge
    {
        get
        {
            return ScopeSettings.InheritDeleteRemoteBranchAfterMerge;
        }

        set
        {
            ScopeSettings.InheritDeleteRemoteBranchAfterMerge = value;
        }
    }

    public bool InheritOutputLanguage
    {
        get
        {
            return ScopeSettings.InheritOutputLanguage;
        }

        set
        {
            ScopeSettings.InheritOutputLanguage = value;
        }
    }

    public string Interval
    {
        get
        {
            return ScopeSettings.Interval;
        }

        set
        {
            ScopeSettings.Interval = value;
        }
    }

    public string DefaultIssueQuery
    {
        get
        {
            return ScopeSettings.DefaultIssueQuery;
        }

        set
        {
            ScopeSettings.DefaultIssueQuery = value;
        }
    }

    public string DefaultReviewQuery
    {
        get
        {
            return ScopeSettings.DefaultReviewQuery;
        }

        set
        {
            ScopeSettings.DefaultReviewQuery = value;
        }
    }

    public TaskDeliveryMode DefaultDeliveryMode
    {
        get
        {
            return ScopeSettings.DefaultDeliveryMode;
        }

        set
        {
            ScopeSettings.DefaultDeliveryMode = value;
        }
    }

    public bool RequireDeliveryApproval
    {
        get
        {
            return ScopeSettings.RequireDeliveryApproval;
        }

        set
        {
            ScopeSettings.RequireDeliveryApproval = value;
        }
    }

    public bool DeleteRemoteBranchAfterMerge
    {
        get
        {
            return ScopeSettings.DeleteRemoteBranchAfterMerge;
        }

        set
        {
            ScopeSettings.DeleteRemoteBranchAfterMerge = value;
        }
    }

    public AppearanceLanguage OutputLanguage
    {
        get
        {
            return ScopeSettings.OutputLanguage;
        }

        set
        {
            ScopeSettings.OutputLanguage = value;
        }
    }

    public AgentRoleAssignmentViewModel ChatAgentRole
    {
        get
        {
            return ScopeSettings.ChatAgentRole;
        }
    }

    public AgentRoleAssignmentViewModel PrepareAgentRole
    {
        get
        {
            return ScopeSettings.PrepareAgentRole;
        }
    }

    public AgentRoleAssignmentViewModel ValidationAgentRole
    {
        get
        {
            return ScopeSettings.ValidationAgentRole;
        }
    }

    public AgentRoleAssignmentViewModel DeveloperAgentRole
    {
        get
        {
            return ScopeSettings.DeveloperAgentRole;
        }
    }

    public AgentRoleAssignmentViewModel ReviewerAgentRole
    {
        get
        {
            return ScopeSettings.ReviewerAgentRole;
        }
    }

    public bool IsConnectionInherited
    {
        get
        {
            return ScopeSettings.IsConnectionInherited;
        }
    }

    public bool CanInheritScopeConnection
    {
        get
        {
            return ScopeSettings.CanInheritScopeConnection;
        }
    }

    public bool ShowConnectionPrompt
    {
        get
        {
            return ScopeSettings.ShowConnectionPrompt;
        }
    }

    public ConnectionObservation? InheritedConnection
    {
        get
        {
            return ScopeSettings.InheritedConnection;
        }
    }

    public bool CanInheritScopeSettings
    {
        get
        {
            return ScopeSettings.CanInheritScopeSettings;
        }
    }

    public bool CanEditScopeInterval
    {
        get
        {
            return ScopeSettings.CanEditScopeInterval;
        }
    }

    public bool CanEditDefaultIssueQuery
    {
        get
        {
            return ScopeSettings.CanEditDefaultIssueQuery;
        }
    }

    public bool DefaultIssueQueryAssignedToMe
    {
        get
        {
            return ScopeSettings.DefaultIssueQueryAssignedToMe;
        }

        set
        {
            ScopeSettings.DefaultIssueQueryAssignedToMe = value;
        }
    }

    public bool CanEditDefaultReviewQuery
    {
        get
        {
            return ScopeSettings.CanEditDefaultReviewQuery;
        }
    }

    public bool DefaultReviewQueryReviewerIsMe
    {
        get
        {
            return ScopeSettings.DefaultReviewQueryReviewerIsMe;
        }

        set
        {
            ScopeSettings.DefaultReviewQueryReviewerIsMe = value;
        }
    }

    public bool CanEditDefaultDeliveryMode
    {
        get
        {
            return ScopeSettings.CanEditDefaultDeliveryMode;
        }
    }

    public bool CanEditRequireDeliveryApproval
    {
        get
        {
            return ScopeSettings.CanEditRequireDeliveryApproval;
        }
    }

    public bool CanEditDeleteRemoteBranchAfterMerge
    {
        get
        {
            return ScopeSettings.CanEditDeleteRemoteBranchAfterMerge;
        }
    }

    [SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<string> DefaultDeliveryModeOptions
    {
        get
        {
            return ScopeSettings.DefaultDeliveryModeOptions;
        }
    }

    public int DefaultDeliveryModeIndex
    {
        get
        {
            return ScopeSettings.DefaultDeliveryModeIndex;
        }

        set
        {
            ScopeSettings.DefaultDeliveryModeIndex = value;
        }
    }

    internal static int DefaultDeliveryModeOrderCount
    {
        get
        {
            return ScopeSettingsViewModel.DefaultDeliveryModeOrderCount;
        }
    }

    internal static int IndexOfDeliveryMode(TaskDeliveryMode mode)
    {
        return ScopeSettingsViewModel.IndexOfDeliveryMode(mode);
    }

    internal static TaskDeliveryMode DeliveryModeAt(int index)
    {
        return ScopeSettingsViewModel.DeliveryModeAt(index);
    }

    public bool CanEditOutputLanguage
    {
        get
        {
            return ScopeSettings.CanEditOutputLanguage;
        }
    }

    [SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<string> OutputLanguageOptions
    {
        get
        {
            return ScopeSettings.OutputLanguageOptions;
        }
    }

    public int OutputLanguageIndex
    {
        get
        {
            return ScopeSettings.OutputLanguageIndex;
        }

        set
        {
            ScopeSettings.OutputLanguageIndex = value;
        }
    }

    public bool ShowProjectNotificationOverride
    {
        get
        {
            return ScopeSettings.ShowProjectNotificationOverride;
        }
    }

    public bool InheritProjectNotificationOverride
    {
        get
        {
            return ScopeSettings.InheritProjectNotificationOverride;
        }

        set
        {
            ScopeSettings.InheritProjectNotificationOverride = value;
        }
    }

    public bool CanEditProjectNotificationOverride
    {
        get
        {
            return ScopeSettings.CanEditProjectNotificationOverride;
        }
    }

    [SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<string> ProjectNotificationOverrideOptions
    {
        get
        {
            return ScopeSettingsViewModel.ProjectNotificationOverrideOptions;
        }
    }

    public int ProjectNotificationOverrideIndex
    {
        get
        {
            return ScopeSettings.ProjectNotificationOverrideIndex;
        }

        set
        {
            ScopeSettings.ProjectNotificationOverrideIndex = value;
        }
    }

    public bool InheritDefaultDeliveryDetailLevel
    {
        get
        {
            return ScopeSettings.InheritDefaultDeliveryDetailLevel;
        }

        set
        {
            ScopeSettings.InheritDefaultDeliveryDetailLevel = value;
        }
    }

    public bool CanEditDefaultDeliveryDetailLevel
    {
        get
        {
            return ScopeSettings.CanEditDefaultDeliveryDetailLevel;
        }
    }

    [SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<string> DefaultDeliveryDetailLevelOptions
    {
        get
        {
            return ScopeSettings.DefaultDeliveryDetailLevelOptions;
        }
    }

    public int DefaultDeliveryDetailLevelIndex
    {
        get
        {
            return ScopeSettings.DefaultDeliveryDetailLevelIndex;
        }

        set
        {
            ScopeSettings.DefaultDeliveryDetailLevelIndex = value;
        }
    }

    public bool InheritDeliveryArtifactRetentionHours
    {
        get
        {
            return ScopeSettings.InheritDeliveryArtifactRetentionHours;
        }

        set
        {
            ScopeSettings.InheritDeliveryArtifactRetentionHours = value;
        }
    }

    public bool CanEditDeliveryArtifactRetentionHours
    {
        get
        {
            return ScopeSettings.CanEditDeliveryArtifactRetentionHours;
        }
    }

    public string DeliveryArtifactRetentionHours
    {
        get
        {
            return ScopeSettings.DeliveryArtifactRetentionHours;
        }

        set
        {
            ScopeSettings.DeliveryArtifactRetentionHours = value;
        }
    }

    public bool InheritDeliveryReviewCleanupAction
    {
        get
        {
            return ScopeSettings.InheritDeliveryReviewCleanupAction;
        }

        set
        {
            ScopeSettings.InheritDeliveryReviewCleanupAction = value;
        }
    }

    public bool CanEditDeliveryReviewCleanupAction
    {
        get
        {
            return ScopeSettings.CanEditDeliveryReviewCleanupAction;
        }
    }

    [SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<string> DeliveryReviewCleanupActionOptions
    {
        get
        {
            return ScopeSettings.DeliveryReviewCleanupActionOptions;
        }
    }

    public int DeliveryReviewCleanupActionIndex
    {
        get
        {
            return ScopeSettings.DeliveryReviewCleanupActionIndex;
        }

        set
        {
            ScopeSettings.DeliveryReviewCleanupActionIndex = value;
        }
    }

    public bool InheritDeliveryArtifactQuotaMegabytes
    {
        get
        {
            return ScopeSettings.InheritDeliveryArtifactQuotaMegabytes;
        }

        set
        {
            ScopeSettings.InheritDeliveryArtifactQuotaMegabytes = value;
        }
    }

    public bool CanEditDeliveryArtifactQuotaMegabytes
    {
        get
        {
            return ScopeSettings.CanEditDeliveryArtifactQuotaMegabytes;
        }
    }

    public string DeliveryArtifactQuotaMegabytes
    {
        get
        {
            return ScopeSettings.DeliveryArtifactQuotaMegabytes;
        }

        set
        {
            ScopeSettings.DeliveryArtifactQuotaMegabytes = value;
        }
    }

    public bool HasConnectionScope
    {
        get
        {
            return ScopeSettings.HasConnectionScope;
        }
    }

    public IAsyncRelayCommand InheritScopeConnectionCommand
    {
        get
        {
            return ScopeSettings.InheritScopeConnectionCommand;
        }
    }

    internal IWorkspaceService WorkspaceService
    {
        get
        {
            return _workspace;
        }
    }

    internal Task RefreshScopeSettingsAsync()
    {
        return ScopeSettings.RefreshAsync();
    }

    private WorkspaceSettingsScope CurrentSettingsScope()
    {
        if (IsAtRoot)
        {
            return new(null);
        }

        var group = SelectedGroup;
        return new(RootDirectory, group?.Provider, group?.Server,
            group is { IsLocal: true, } ? "local" : group?.NamespacePath, SelectedProject?.Registration.ProjectStateId,
            SelectedProject?.Registration.Identity);
    }

    private Task LoadScopeSettingsAsync(bool force = false)
    {
        return ScopeSettings.LoadAsync(force);
    }

    private void RefreshAgentAssignmentSnapshots()
    {
        ScopeSettings.RefreshAgentAssignmentSnapshots();
    }

    private void QueueScopeSettings(WorkspaceSettingsScope scope, WorkspaceScopeOverrides overrides)
    {
        ScopeSettings.QueueScopeSettings(scope, overrides);
    }

    private bool MatchesGroupConnection(ConnectionObservation connection)
    {
        return ScopeSettings.MatchesGroupConnection(connection);
    }
}