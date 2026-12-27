// -----------------------------------------------------------------------
// <copyright file="ChatActionEventViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ChatActionEventViewModel : ObservableObject
{
    private readonly Action<Guid, bool>? _onExpandedChanged;

    public ChatActionEventViewModel(
        in Guid messageId,
        ChatActionEvent actionEvent,
        string timestampLabel,
        bool isExpanded = false,
        Action<Guid, bool>? onExpandedChanged = null)
    {
        MessageId = messageId;
        Event = actionEvent;
        TimestampLabel = timestampLabel;
        IsExpanded = isExpanded;
        _onExpandedChanged = onExpandedChanged;
    }

    public Guid MessageId { get; }

    public ChatActionEvent Event { get; }

    public string Summary
    {
        get
        {
            return Event.Summary;
        }
    }

    public string TimestampLabel { get; }

    public string TargetLabel
    {
        get
        {
            return Event.TargetLabel ?? "";
        }
    }

    public bool HasTarget
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Event.TargetLabel)
                && (Event.TargetUrl is not null || Event.TargetContext is not null);
        }
    }

    public bool IsExternalLink
    {
        get
        {
            return Event.TargetUrl is not null;
        }
    }

    public bool HasDetails
    {
        get
        {
            return Event.Details is { Count: > 0, };
        }
    }

    public IReadOnlyList<ChatActionEventDetail> Details
    {
        get
        {
            return Event.Details ?? [];
        }
    }

    public bool IsSuccess
    {
        get
        {
            return Event.Kind == ChatEventKind.Success;
        }
    }

    public bool IsWarning
    {
        get
        {
            return Event.Kind == ChatEventKind.Warning;
        }
    }

    public bool IsFailure
    {
        get
        {
            return Event.Kind == ChatEventKind.Failure;
        }
    }

    public bool IsInfo
    {
        get
        {
            return Event.Kind == ChatEventKind.Info;
        }
    }

    public MaterialIconKind KindIcon
    {
        get
        {
            return Event.Kind switch
            {
                ChatEventKind.Success => MaterialIconKind.CheckCircleOutline,
                ChatEventKind.Warning => MaterialIconKind.AlertOutline,
                ChatEventKind.Failure => MaterialIconKind.AlertCircleOutline,
                _ => MaterialIconKind.CogOutline,
            };
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpandIcon))]
    public partial bool IsExpanded { get; set; }

    public MaterialIconKind ExpandIcon
    {
        get
        {
            return IsExpanded ? MaterialIconKind.ChevronDown : MaterialIconKind.ChevronRight;
        }
    }

    [RelayCommand]
    private void ToggleExpanded()
    {
        if (!HasDetails)
        {
            return;
        }

        IsExpanded = !IsExpanded;
        _onExpandedChanged?.Invoke(MessageId, IsExpanded);
    }
}