// -----------------------------------------------------------------------
// <copyright file="ProjectPlannerViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.IO;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ProjectPlannerViewModel : ObservableObject
{
    private readonly AggregateChatScope _scope;

    internal ProjectPlannerViewModel(AggregateChatScope scope, ProjectLocations choices, ProjectDestination? saved = null)
    {
        _scope = scope;
        Workspaces = choices.Roots;
        Accounts = choices.Accounts;
        WorkspaceRoot = Workspaces.FirstOrDefault(path => path == saved?.Root) ?? (Workspaces.Count > 0 ? Workspaces[0] : null);
        Account = Accounts.FirstOrDefault(item => item.Id == saved?.Account.Id) ?? (Accounts.Count > 0 ? Accounts[0] : null);
        if (saved is not null && Account?.Id == saved.Account.Id && CanChooseNamespace)
        {
            SetNamespaces([], saved.NamespacePath);
        }

        RepositoryName = saved?.Name ?? "";
        Folder = saved is null || saved.RelativePath == saved.Name ? "" : saved.RelativePath;
        Branch = saved?.DefaultBranch ?? "main";
        IsPrivate = saved?.IsPrivate ?? true;
    }

    public IReadOnlyList<string> Workspaces { get; }

    [ObservableProperty]
    public partial IReadOnlyList<ProviderConnection> Accounts { get; private set; } = [];

    internal void UpdateAccounts(IReadOnlyList<ConnectionObservation> connections)
    {
        var available = ProjectLocations.ConnectedAccounts(_scope, connections);
        if (Accounts.SequenceEqual(available))
        {
            return;
        }

        var selected = Account;
        var existing = available.FirstOrDefault(item => item.Id == selected?.Id);
        var owner = NamespacePath;
        var groups = Namespaces;
        Accounts = available;
        Account = existing ?? (selected is null && available.Length == 1 ? available[0] : null);
        if (existing is null)
        {
            return;
        }

        SetNamespaces(groups, owner);
    }

    [ObservableProperty]
    public partial string? WorkspaceRoot { get; set; }

    [ObservableProperty]
    public partial ProviderConnection? Account { get; set; }

    [ObservableProperty]
    public partial string? NamespacePath { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> Namespaces { get; private set; } = [];

    [ObservableProperty]
    public partial string RepositoryName { get; set; } = "";

    [ObservableProperty]
    public partial string Folder { get; set; } = "";

    [ObservableProperty]
    public partial string Branch { get; set; } = "main";

    [ObservableProperty]
    public partial bool IsPrivate { get; set; } = true;

    private string? FixedNamespace
    {
        get
        {
            return _scope.Provider is not null && _scope.GroupPath != "local" ? _scope.GroupPath : null;
        }
    }

    public bool CanChooseNamespace
    {
        get
        {
            return Account is not null && FixedNamespace is null;
        }
    }

    public bool CanChooseWorkspace
    {
        get
        {
            return _scope.WorkspacePath is null && Workspaces.Count > 1;
        }
    }

    public string CheckoutPreview
    {
        get
        {
            var relative = string.IsNullOrWhiteSpace(Folder) ? RepositoryName : Folder;
            return Path.Combine(WorkspaceRoot ?? "", relative.Replace('/', Path.DirectorySeparatorChar));
        }
    }

    public string RemotePreview
    {
        get
        {
            return Destination?.Remote ?? "";
        }
    }

    public string Visibility
    {
        get
        {
            return IsPrivate ? Localization.Chat.PrivateStarter : Localization.Chat.PublicStarter;
        }
    }

    public string Hint
    {
        get
        {
            if (string.IsNullOrEmpty(WorkspaceRoot))
            {
                return Localization.Chat.ProjectChooseLocation;
            }

            if (Account is null)
            {
                return Localization.Chat.ProjectConnect;
            }

            if (string.IsNullOrWhiteSpace(RepositoryName) || string.IsNullOrWhiteSpace(NamespacePath))
            {
                return Localization.Chat.ProjectNameRequired;
            }

            return string.IsNullOrWhiteSpace(Branch) ? Localization.Chat.ProjectBranchRequired : "";
        }
    }

    public ProjectDestination? Destination
    {
        get
        {
            if (Account is null || WorkspaceRoot is null || NamespacePath is null || Hint.Length != 0)
            {
                return null;
            }

            var relative = string.IsNullOrWhiteSpace(Folder) ? RepositoryName.Trim() : Folder.Trim().Replace('\\', '/');
            return new(Account, WorkspaceRoot, NamespacePath.Trim(), RepositoryName.Trim(), IsPrivate, Branch.Trim(), relative);
        }
    }

    partial void OnAccountChanged(ProviderConnection? value)
    {
        SetNamespaces([], FixedNamespace ?? value?.LastKnownLogin);
        OnPropertyChanged(nameof(CanChooseNamespace));
    }

    internal void SetNamespaces(IReadOnlyList<string> groups, string? selected)
    {
        if (Account is null || FixedNamespace is not null)
        {
            Namespaces = Account is not null && FixedNamespace is { } path ? [path,] : [];
            NamespacePath = Account is null ? null : FixedNamespace;
            return;
        }

        var personal = Account.LastKnownLogin;
        var candidates = selected is null ? groups : groups.Prepend(selected);
        var options = candidates.Where(item => !string.IsNullOrWhiteSpace(item)
                && !item.Equals(personal, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase);
        string[] paths = [personal, .. options,];
        Namespaces = paths;
        NamespacePath = paths.FirstOrDefault(item => item.Equals(selected, StringComparison.OrdinalIgnoreCase));
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not (nameof(WorkspaceRoot) or nameof(Account) or nameof(NamespacePath)
            or nameof(RepositoryName) or nameof(Folder) or nameof(Branch) or nameof(IsPrivate)))
        {
            return;
        }

        OnPropertyChanged(nameof(CheckoutPreview));
        OnPropertyChanged(nameof(RemotePreview));
        OnPropertyChanged(nameof(Visibility));
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(Destination));
    }
}