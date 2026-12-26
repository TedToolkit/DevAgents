// -----------------------------------------------------------------------
// <copyright file="AgentProfileChoice.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record AgentProfileChoice(
    Guid? ProfileId,
    RuntimeKind Runtime,
    string Label,
    bool IsExhausted = false,
    bool IsUnavailable = false)
{
    public override string ToString()
    {
        return Label;
    }
}