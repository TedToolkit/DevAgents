// -----------------------------------------------------------------------
// <copyright file="ChatReplyOptionResponse.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Chat;

internal sealed record ChatReplyOptionResponse(string? Label, string? Description, bool IsRecommended);