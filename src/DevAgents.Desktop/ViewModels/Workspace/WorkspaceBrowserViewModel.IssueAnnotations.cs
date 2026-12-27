// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.IssueAnnotations.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.Input;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    public string IssueAnnotationDraft
    {
        get
        {
            return IssueAnnotations.IssueAnnotationDraft;
        }

        set
        {
            IssueAnnotations.IssueAnnotationDraft = value;
        }
    }

    public bool HasGeneralIssueAnnotation
    {
        get
        {
            return IssueAnnotations.HasGeneralIssueAnnotation;
        }

        set
        {
            IssueAnnotations.HasGeneralIssueAnnotation = value;
        }
    }

    public string IssueAnnotationDiagnostic
    {
        get
        {
            return IssueAnnotations.IssueAnnotationDiagnostic;
        }

        set
        {
            IssueAnnotations.IssueAnnotationDiagnostic = value;
        }
    }

    public IReadOnlyList<IssueAnnotationCommentViewModel> IssueAnnotationComments
    {
        get
        {
            return IssueAnnotations.IssueAnnotationComments;
        }

        set
        {
            IssueAnnotations.IssueAnnotationComments = value;
        }
    }

    public bool HideIssueAnnotations
    {
        get
        {
            return IssueAnnotations.HideIssueAnnotations;
        }

        set
        {
            IssueAnnotations.HideIssueAnnotations = value;
        }
    }

    public bool IsGeneralAnnotationSelected
    {
        get
        {
            return IssueAnnotations.IsGeneralAnnotationSelected;
        }

        set
        {
            IssueAnnotations.IsGeneralAnnotationSelected = value;
        }
    }

    public int IssueAnnotationCount
    {
        get
        {
            return IssueAnnotations.IssueAnnotationCount;
        }
    }

    public bool HasIssueAnnotationItems
    {
        get
        {
            return IssueAnnotations.HasIssueAnnotationItems;
        }
    }

    public bool ShowIssueAnnotations
    {
        get
        {
            return IssueAnnotations.ShowIssueAnnotations;
        }
    }

    public bool HasIssueAnnotations
    {
        get
        {
            return IssueAnnotations.HasIssueAnnotations;
        }
    }

    public bool CanEditIssueAnnotations
    {
        get
        {
            return IssueAnnotations.CanEditIssueAnnotations;
        }
    }

    public bool HasUnsavedIssueAnnotation
    {
        get
        {
            return IssueAnnotations.HasUnsavedIssueAnnotation;
        }
    }

    public IRelayCommand ToggleIssueAnnotationsCommand
    {
        get
        {
            return IssueAnnotations.ToggleIssueAnnotationsCommand;
        }
    }

    public IRelayCommand<IssueAnnotationCommentViewModel?> RemoveIssueAnnotationCommentCommand
    {
        get
        {
            return IssueAnnotations.RemoveIssueAnnotationCommentCommand;
        }
    }

    public IRelayCommand RemoveGeneralIssueAnnotationCommand
    {
        get
        {
            return IssueAnnotations.RemoveGeneralIssueAnnotationCommand;
        }
    }

    internal IssueAnnotationCommentViewModel? AddIssueAnnotationComment(string quote, int? textOffset)
    {
        return IssueAnnotations.AddComment(quote, textOffset);
    }

    internal Task<bool> FlushIssueAnnotationsAsync()
    {
        return IssueAnnotations.FlushAsync();
    }

    private void LoadIssueAnnotation(bool reset)
    {
        IssueAnnotations.Load(reset);
    }

    private void RefreshAnnotationSourceRevisions()
    {
        IssueAnnotations.RefreshSourceRevisions();
    }
}