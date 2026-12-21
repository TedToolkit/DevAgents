// -----------------------------------------------------------------------
// <copyright file="PrototypeWorkflowCard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using TedToolkit.DevAgents.Desktop.Prototype.Models;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeWorkflowCard(PrototypeWorkflowStep step, Action<PrototypeWorkflowStep> select) : ObservableObject
{
    public PrototypeWorkflowStep Step { get; } = step;

    public IRelayCommand Select { get; } = new RelayCommand(() => select(step));

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}