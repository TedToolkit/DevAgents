// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Activity.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Collections;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    public AgentActivityItem? CurrentActivityTicker
    {
        get
        {
            return ActivityFeed.CurrentActivityTicker;
        }
    }

    public int ActionRequiredActivityCount
    {
        get
        {
            return ActivityFeed.ActionRequiredActivityCount;
        }
    }

    public string ActivitySearchQuery
    {
        get
        {
            return ActivityFeed.ActivitySearchQuery;
        }

        set
        {
            ActivityFeed.ActivitySearchQuery = value;
        }
    }

    public bool HasFilteredActivityMessages
    {
        get
        {
            return ActivityFeed.HasFilteredActivityMessages;
        }
    }

    public bool HasAnyActivityMessages
    {
        get
        {
            return ActivityFeed.HasAnyActivityMessages;
        }
    }

    public AvaloniaList<AgentActivityItem> FilteredActivityMessages
    {
        get
        {
            return ActivityFeed.FilteredActivityMessages;
        }
    }

    public AvaloniaList<AgentActivityItem> VisibleActivityMessages
    {
        get
        {
            return ActivityFeed.VisibleActivityMessages;
        }
    }

    public bool HasActivityTicker
    {
        get
        {
            return ActivityFeed.HasActivityTicker;
        }
    }

    public string ActivityTickerText
    {
        get
        {
            return ActivityFeed.ActivityTickerText;
        }
    }

    public bool HasActivitySearchQuery
    {
        get
        {
            return ActivityFeed.HasActivitySearchQuery;
        }
    }

    public string ActivityStatusTooltip
    {
        get
        {
            return ActivityFeed.ActivityStatusTooltip;
        }
    }

    public IRelayCommand ClearActivitySearchCommand
    {
        get
        {
            return ActivityFeed.ClearActivitySearchCommand;
        }
    }

    public IAsyncRelayCommand ClearCompletedActivityCommand
    {
        get
        {
            return ActivityFeed.ClearCompletedActivityCommand;
        }
    }

    public IAsyncRelayCommand<AgentActivityItem?> ActivateActivityMessageCommand
    {
        get
        {
            return ActivityFeed.ActivateActivityMessageCommand;
        }
    }

    internal void SetActivityTickerHovered(bool hovered)
    {
        ActivityFeed.SetTickerHovered(hovered);
    }

    internal void OpenActivityPopup()
    {
        ActivityFeed.OpenPopup();
    }

    internal void CloseActivityPopup()
    {
        ActivityFeed.ClosePopup();
    }

    private void InitializeActivityFeed()
    {
        ActivityFeed.Initialize();
    }

    private void RefreshActivityLocalization()
    {
        ActivityFeed.RefreshLocalization();
    }

    private Task ReconcilePendingDecisionsActivityAsync()
    {
        return ActivityFeed.ReconcilePendingDecisionsAsync();
    }
}