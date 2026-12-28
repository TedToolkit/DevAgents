// -----------------------------------------------------------------------
// <copyright file="IChatDictationService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Services;

public interface IChatDictationService
{
    /// <summary>Capture one draft. Stopping finishes recognition, cancellation discards captured speech.</summary>
    Task<string> DictateAsync(Task stop, IProgress<int> audioLevel, CancellationToken cancellationToken);
}