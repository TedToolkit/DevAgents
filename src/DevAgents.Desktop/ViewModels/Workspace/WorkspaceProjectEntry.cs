// -----------------------------------------------------------------------
// <copyright file="WorkspaceProjectEntry.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media.Imaging;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceProjectEntry : ObservableObject
{
    public WorkspaceProjectEntry(string name, string group, string relativePath, GitCheckout? checkout,
        ProjectObservation? project, RepositoryPlatform? provider = null, string? server = null, string? fullName = null,
        string? displayNameOverride = null)
    {
        Name = name;
        Group = group;
        RelativePath = relativePath;
        Provider = provider;
        Server = server;
        FullName = fullName;
        DisplayNameOverride = displayNameOverride;
        Checkout = checkout;
        Project = project;
    }

    public string Name { get; private set; }

    public string Group { get; private set; }

    public string RelativePath { get; }

    public RepositoryPlatform? Provider { get; private set; }

    public string? Server { get; private set; }

    public string? FullName { get; private set; }

    public string? DisplayNameOverride { get; private set; }

    public MaterialIconKind Icon
    {
        get
        {
            return Provider switch
            {
                RepositoryPlatform.GitHub => MaterialIconKind.Github,
                RepositoryPlatform.GitLab => MaterialIconKind.Gitlab,
                _ => MaterialIconKind.SourceRepository,
            };
        }
    }

    [ObservableProperty]
    public partial GitCheckout? Checkout { get; set; }

    [ObservableProperty]
    public partial ProjectObservation? Project { get; set; }

    internal ProjectPageViewModel Content { get; } = new();

    public DiagnosticState Diagnostics
    {
        get
        {
            return Content.Diagnostics;
        }
    }

    private ReadOnlyMemory<byte>? _avatarSource;

    private IReadOnlyList<ScopeDiagnostic> _projectDiagnostics = [];

    partial void OnProjectChanged(ProjectObservation? oldValue, ProjectObservation? newValue)
    {
        if (oldValue?.Registration.Identity != newValue?.Registration.Identity
            || oldValue?.Registration.ProjectStateId != newValue?.Registration.ProjectStateId
            || oldValue?.Registration.ConnectionId != newValue?.Registration.ConnectionId
            || oldValue?.Registration.ConnectionAccountId != newValue?.Registration.ConnectionAccountId)
        {
            Content.InvalidateAuthority();
        }

        if (oldValue?.Presentation?.Description != newValue?.Presentation?.Description)
        {
            OnPropertyChanged(nameof(Description));
            OnPropertyChanged(nameof(PresentationTooltip));
        }

        var avatar = newValue?.Presentation?.Avatar;
        if (_avatarSource.HasValue != avatar.HasValue
            || (_avatarSource.HasValue && avatar.HasValue && !_avatarSource.Value.Span.SequenceEqual(avatar.Value.Span)))
        {
            _avatarSource = avatar;
            OnPropertyChanged(nameof(Avatar));
        }

        RefreshDiagnostics();
    }

    partial void OnCheckoutChanged(GitCheckout? value)
    {
        RefreshDiagnostics();
    }

    public IReadOnlyList<ScopeDiagnostic> ReadDiagnostics()
    {
        return _projectDiagnostics;
    }

    private List<ScopeDiagnostic> BuildDiagnostics()
    {
        var messages = new List<ScopeDiagnostic>(Diagnostics.Actions);
        if (Project is { } project)
        {
            var severity = project.Issues.State switch
            {
                IssueSyncState.Disconnected or IssueSyncState.Unavailable => DiagnosticSeverity.Error,
                IssueSyncState.Stale => DiagnosticSeverity.Warning,
                _ => DiagnosticSeverity.Info,
            };
            var diagnostic = project.Issues.Diagnostic;
            if (!project.IsStartupPreview && string.IsNullOrWhiteSpace(diagnostic))
            {
                diagnostic = project.Issues.State switch
                {
                    IssueSyncState.Disconnected => Localization.Workspace.SelectConnection,
                    IssueSyncState.Stale => Localization.Issues.SyncStale,
                    _ => null,
                };
            }

            Add(diagnostic, severity);
            if (project.Reviews is { Diagnostic: { Length: > 0, } reviewDiagnostic, } reviews)
            {
                Add(reviewDiagnostic, reviews.State is IssueSyncState.Disconnected or IssueSyncState.Unavailable
                    ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning);
            }

            Add(project.Diagnostic, DiagnosticSeverity.Warning);
        }

        Add(Checkout?.Diagnostic, DiagnosticSeverity.Warning);
        return messages;

        void Add(string? message, DiagnosticSeverity severity)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            messages.Add(new(severity, message));
        }
    }

    public void RefreshDiagnostics()
    {
        var messages = BuildDiagnostics();
        if (_projectDiagnostics.SequenceEqual(messages))
        {
            return;
        }

        _projectDiagnostics = messages;
    }

    public string? Description
    {
        get
        {
            return Project?.Presentation?.Description;
        }
    }

    public Bitmap? Avatar
    {
        get
        {
            return ProjectAvatarImages.Get(_avatarSource);
        }
    }

    public string? PresentationTooltip
    {
        get
        {
            var fullName = FullName ?? DisplayName;
            if (!string.IsNullOrWhiteSpace(Description))
            {
                return $"{fullName}\n{Description}";
            }

            return fullName == DisplayName ? null : fullName;
        }
    }

    public string DisplayName
    {
        get
        {
            return DisplayNameOverride ?? Name;
        }
    }

    public string Tooltip
    {
        get
        {
            if (string.IsNullOrWhiteSpace(FullName))
            {
                return RelativePath;
            }

            var baseLabel = Provider == RepositoryPlatform.GitHub || string.IsNullOrWhiteSpace(Server)
                ? FullName
                : $"{Server}/{FullName}";
            if (RelativePath != "." && (DisplayNameOverride is not null
                    || !string.Equals(Path.GetFileName(RelativePath), Name, StringComparison.OrdinalIgnoreCase)))
            {
                return $"{baseLabel} · {RelativePath}";
            }

            return baseLabel;
        }
    }

    public WorkspaceProjectEntry WithDisplayNameOverride(string displayNameOverride)
    {
        return new(Name, Group, RelativePath, Checkout, Project, Provider, Server, FullName, displayNameOverride);
    }

    public void UpdateObservation(GitCheckout? checkout, ProjectObservation? project)
    {
        Checkout = checkout;
        Project = project;
    }

    internal void UpdateFrom(WorkspaceProjectEntry incoming)
    {
        if (!HasSameStructure(incoming))
        {
            Name = incoming.Name;
            Group = incoming.Group;
            Provider = incoming.Provider;
            Server = incoming.Server;
            FullName = incoming.FullName;
            DisplayNameOverride = incoming.DisplayNameOverride;
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(Group));
            OnPropertyChanged(nameof(Provider));
            OnPropertyChanged(nameof(Server));
            OnPropertyChanged(nameof(FullName));
            OnPropertyChanged(nameof(DisplayNameOverride));
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(Icon));
            OnPropertyChanged(nameof(Tooltip));
            OnPropertyChanged(nameof(PresentationTooltip));
        }

        UpdateObservation(incoming.Checkout, incoming.Project);
    }

    public bool HasSameStructure(WorkspaceProjectEntry other)
    {
        return string.Equals(RelativePath, other.RelativePath, StringComparison.Ordinal)
            && string.Equals(Name, other.Name, StringComparison.Ordinal)
            && string.Equals(DisplayName, other.DisplayName, StringComparison.Ordinal)
            && string.Equals(Tooltip, other.Tooltip, StringComparison.Ordinal)
            && string.Equals(Group, other.Group, StringComparison.Ordinal)
            && Provider == other.Provider
            && string.Equals(Server, other.Server, StringComparison.Ordinal)
            && string.Equals(FullName, other.FullName, StringComparison.Ordinal);
    }
}