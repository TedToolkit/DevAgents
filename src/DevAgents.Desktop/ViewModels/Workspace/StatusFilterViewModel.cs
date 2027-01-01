// -----------------------------------------------------------------------
// <copyright file="StatusFilterViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class StatusFilterViewModel<TStatus>(
    ArchiveFilter initialArchive,
    Func<TStatus, string> statusText,
    Func<TStatus, bool> isArchived,
    Func<string> activeText,
    Func<string> archivedText,
    Action changed,
    bool showArchiveWithStatus) : ObservableObject
    where TStatus : struct, Enum
{
    public ArchiveFilter Archive { get; private set; } = initialArchive;

    public TStatus? Status { get; private set; }

    public bool HasFilter
    {
        get
        {
            return HasStatus || Archive != ArchiveFilter.All;
        }
    }

    public bool HasStatus
    {
        get
        {
            return Status.HasValue;
        }
    }

    public bool ShowArchive
    {
        get
        {
            return Archive != ArchiveFilter.All && (showArchiveWithStatus || !HasStatus);
        }
    }

    public string StatusLabel
    {
        get
        {
            return Status is { } status ? statusText(status) : "";
        }
    }

    public string ArchiveLabel
    {
        get
        {
            return Archive switch
            {
                ArchiveFilter.Active => activeText(),
                ArchiveFilter.Archived => archivedText(),
                _ => "",
            };
        }
    }

    public bool Matches(TStatus status)
    {
        if (Status is { } selected)
        {
            return EqualityComparer<TStatus>.Default.Equals(selected, status);
        }

        return Archive switch
        {
            ArchiveFilter.Active => !isArchived(status),
            ArchiveFilter.Archived => isArchived(status),
            _ => true,
        };
    }

    internal void Set(ArchiveFilter archive, TStatus? status = null)
    {
        if (Archive == archive && Nullable.Equals(Status, status))
        {
            return;
        }

        Archive = archive;
        Status = status;
        OnPropertyChanged(nameof(Archive));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(HasFilter));
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(ShowArchive));
        RefreshLocalization();
        changed();
    }

    internal void RefreshLocalization()
    {
        OnPropertyChanged(nameof(ArchiveLabel));
        OnPropertyChanged(nameof(StatusLabel));
    }

    [RelayCommand]
    private void SelectArchive(ArchiveFilter archive)
    {
        Set(archive);
    }

    [RelayCommand]
    private void ToggleStatus(TStatus status)
    {
        Set(Archive, Nullable.Equals<TStatus>(Status, status) ? null : status);
    }

    [RelayCommand]
    private void ClearStatus()
    {
        Set(Archive);
    }

    [RelayCommand]
    private void ClearArchive()
    {
        Set(ArchiveFilter.All, Status);
    }
}