// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Setup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    public ObservableCollection<ProjectSetupCategoryViewModel> SetupCategories
    {
        get
        {
            return Setup.SetupCategories;
        }
    }

    public ObservableCollection<ProjectSetupBranchOption> SetupBranches
    {
        get
        {
            return Setup.SetupBranches;
        }
    }

    public string DefaultBranchName
    {
        get
        {
            return Setup.DefaultBranchName;
        }

        set
        {
            Setup.DefaultBranchName = value;
        }
    }

    public string SelectedSetupBranch
    {
        get
        {
            return Setup.SelectedSetupBranch;
        }

        set
        {
            Setup.SelectedSetupBranch = value;
        }
    }

    public ProjectSetupBranchOption? SelectedSetupBranchOption
    {
        get
        {
            return Setup.SelectedSetupBranchOption;
        }

        set
        {
            Setup.SelectedSetupBranchOption = value;
        }
    }

    public Uri? DefaultBranchUrl
    {
        get
        {
            return Setup.DefaultBranchUrl;
        }
    }

    public Uri? SelectedSetupBranchUrl
    {
        get
        {
            return Setup.SelectedSetupBranchUrl;
        }
    }

    public bool CanInheritSetup
    {
        get
        {
            return Setup.CanInheritSetup;
        }
    }

    public bool IsVerificationInherited
    {
        get
        {
            return Setup.IsVerificationInherited;
        }

        set
        {
            Setup.IsVerificationInherited = value;
        }
    }

    public bool CanEditVerification
    {
        get
        {
            return Setup.CanEditVerification;
        }
    }

    public string SetupBranchInheritanceHint
    {
        get
        {
            return Setup.SetupBranchInheritanceHint;
        }
    }

    public string SetupRevisionText
    {
        get
        {
            return Setup.SetupRevisionText;
        }

        set
        {
            Setup.SetupRevisionText = value;
        }
    }

    public string VerificationScriptPath
    {
        get
        {
            return Setup.VerificationScriptPath;
        }

        set
        {
            Setup.VerificationScriptPath = value;
        }
    }

    public string VerificationPrompt
    {
        get
        {
            return Setup.VerificationPrompt;
        }

        set
        {
            Setup.VerificationPrompt = value;
        }
    }

    public string VerificationScriptStatusText
    {
        get
        {
            return Setup.VerificationScriptStatusText;
        }

        set
        {
            Setup.VerificationScriptStatusText = value;
        }
    }

    public string SetupContextMapPreview
    {
        get
        {
            return Setup.SetupContextMapPreview;
        }

        set
        {
            Setup.SetupContextMapPreview = value;
        }
    }

    public string SetupStatusMessage
    {
        get
        {
            return Setup.SetupStatusMessage;
        }

        set
        {
            Setup.SetupStatusMessage = value;
        }
    }

    public string SetupBranchDiagnostic
    {
        get
        {
            return Setup.SetupBranchDiagnostic;
        }

        set
        {
            Setup.SetupBranchDiagnostic = value;
        }
    }

    public IRelayCommand ToggleVerificationInheritanceCommand
    {
        get
        {
            return Setup.ToggleVerificationInheritanceCommand;
        }
    }

    internal Task CommitProjectSetupAsync()
    {
        return Setup.CommitProjectSetupAsync();
    }

    internal Task SwitchSetupBranchAsync(string branch)
    {
        return Setup.SwitchSetupBranchAsync(branch);
    }

    private void SyncSetupFromProject(ProjectObservation? project)
    {
        Setup.SyncFromProject(project);
    }
}