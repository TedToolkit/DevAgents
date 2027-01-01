// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Issues.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    public IReadOnlyList<ManagedIssue> ManagedIssues
    {
        get
        {
            return IssuesModel.ManagedIssues;
        }

        set
        {
            IssuesModel.ManagedIssues = value;
        }
    }

    public bool IsIssueDetailOpen
    {
        get
        {
            return IssuesModel.IsIssueDetailOpen;
        }

        set
        {
            IssuesModel.IsIssueDetailOpen = value;
        }
    }

    public ManagedIssue? DetailIssue
    {
        get
        {
            return IssuesModel.DetailIssue;
        }

        set
        {
            IssuesModel.DetailIssue = value;
        }
    }

    public ObservedIssue? IssueDetailSource
    {
        get
        {
            return IssuesModel.IssueDetailSource;
        }

        set
        {
            IssuesModel.IssueDetailSource = value;
        }
    }

    public IReadOnlyList<IssueRelationshipRow> IssueRelationships
    {
        get
        {
            return IssuesModel.IssueRelationships;
        }
    }

    public bool HasIssueRelationships
    {
        get
        {
            return IssuesModel.HasIssueRelationships;
        }
    }

    public bool IssueRelationshipsIncomplete
    {
        get
        {
            return IssuesModel.IssueRelationshipsIncomplete;
        }
    }

    public bool CanOpenIssueDetail
    {
        get
        {
            return IssuesModel.CanOpenIssueDetail;
        }
    }

    public bool CanOpenIssueChat
    {
        get
        {
            return IssuesModel.CanOpenIssueChat;
        }
    }

    public string IssueDetailReference
    {
        get
        {
            return IssuesModel.IssueDetailReference;
        }
    }

    public string IssueDetailNativeReference
    {
        get
        {
            return IssuesModel.IssueDetailNativeReference;
        }
    }

    public IReadOnlyList<TaskOverview> IssueLinkedTasks
    {
        get
        {
            return IssuesModel.IssueLinkedTasks;
        }
    }

    public IReadOnlyList<TaskPreparationItem> IssuePreparationRequests
    {
        get
        {
            return IssuesModel.IssuePreparationRequests;
        }
    }

    public bool HasIssuePreparationRequests
    {
        get
        {
            return IssuesModel.HasIssuePreparationRequests;
        }
    }

    public string IssueLinkedTaskText
    {
        get
        {
            return IssuesModel.IssueLinkedTaskText;
        }
    }

    public string IssueHistoryText
    {
        get
        {
            return IssuesModel.IssueHistoryText;
        }
    }

    internal ChatContext? IssueChatContext
    {
        get
        {
            return IssuesModel.IssueChatContext;
        }
    }

    internal Task RefreshManagedIssueDataAsync()
    {
        return LoadManagedIssueDataAsync();
    }

    [RelayCommand]
    private void OpenIssueDetail()
    {
        if (!HasConnectedProject || SelectedIssue is not { } source)
        {
            return;
        }

        ShowIssueDetail(source.Issue.Id);
    }

    [RelayCommand]
    private void CloseIssueDetail()
    {
        ResetIssueDetail();
        RecordNavigation();
    }

    private void ResetIssueDetail()
    {
        IssuesModel.ResetDetail();
    }

    internal async Task<bool> NavigateToManagedIssueAsync(int id)
    {
        var registration = SelectedProject?.Registration;
        var root = RootDirectory;
        await LoadManagedIssueDataAsync().ConfigureAwait(true);
        if (!HasConnectedProject || registration is null || !SamePresentationScope(root, registration)
            || ManagedIssues.FirstOrDefault(issue => issue.Id == id) is not { } issue)
        {
            return false;
        }

        SelectedProjectTab = ProjectTabIndex.ISSUES;
        ShowIssueDetail(issue.Source.Issue.Id);
        return true;
    }

    private void ShowIssueDetail(long nativeId)
    {
        ResetTaskDetail();
        IssuesModel.OpenDetail(nativeId);
        RecordNavigation();
    }

    private Task LoadManagedIssueDataAsync(bool reuse = false)
    {
        if (_managedIssueService is null || SelectedProject is not { } project || _activeProjectPage is not { } page)
        {
            ManagedIssues = [];
            return Task.CompletedTask;
        }

        return ReadProjectContentAsync(page, project.Registration, page.ManagedIssues, nameof(page.ManagedIssues),
            () => _managedIssueService.ReadAsync(project.Registration.Identity, CancellationToken.None), reuse,
            issues =>
            {
                ManagedIssues = issues;
                IssuesModel.UpdateDetail(false);
                if (string.IsNullOrWhiteSpace(Search))
                {
                    return;
                }

                FilterIssues();
            });
    }

    private void ClearManagedIssueData()
    {
        IssuesModel.Clear();
    }

    private void RefreshIssueLocalization()
    {
        IssuesModel.RefreshLocalization();
    }
}