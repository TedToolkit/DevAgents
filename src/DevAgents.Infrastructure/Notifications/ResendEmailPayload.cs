// -----------------------------------------------------------------------
// <copyright file="ResendEmailPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Infrastructure.Notifications;

internal sealed record ResendEmailPayload(
    string From,
    IReadOnlyList<string> To,
    string Subject,
    string Text,
    string Html,
    IReadOnlyDictionary<string, string>? Headers = null);