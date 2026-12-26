// -----------------------------------------------------------------------
// <copyright file="TaskRevisionReceipt.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public sealed record TaskRevisionReceipt(ChatContext Scope, Guid ProposalId, int ProposalRevision, int PreviousRevision,
    int DefinitionRevision, string PreviousDefinitionDigest, string DefinitionDigest, string PayloadDigest, string ContextDigest,
    DateTimeOffset ApprovedAt, PreparationAttempt? Attempt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool LegacyIdentity = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HumanEdited = false);