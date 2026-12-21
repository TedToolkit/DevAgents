// -----------------------------------------------------------------------
// <copyright file="OwnerApprovalReceipt.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Authorization;

public sealed class OwnerApprovalReceipt
{
    internal OwnerApprovalReceipt(ChatContext scope, in Guid proposalId, int revision, AgentEffect effect, string payloadDigest,
        string contextDigest, in DateTimeOffset approvedAt)
    {
        Scope = scope;
        ProposalId = proposalId;
        Revision = revision;
        Effect = effect;
        PayloadDigest = payloadDigest;
        ContextDigest = contextDigest;
        ApprovedAt = approvedAt;
    }

    public ChatContext Scope { get; }

    public Guid ProposalId { get; }

    public int Revision { get; }

    public AgentEffect Effect { get; }

    public string PayloadDigest { get; }

    public string ContextDigest { get; }

    public DateTimeOffset ApprovedAt { get; }

    internal bool Approves(ChatContext scope, AgentEffect effect, string payloadDigest, string contextDigest)
    {
        return Scope == scope && Effect == effect && PayloadDigest == payloadDigest && ContextDigest == contextDigest
            && AgentEffectPolicy.Allows(effect, AgentEffectPolicy.HOST_DECISIONS, AgentEffectPolicy.HOST_DECISIONS, Effect);
    }
}