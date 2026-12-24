// -----------------------------------------------------------------------
// <copyright file="FileLockOptions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Options;

public sealed class FileLockOptions
{
    public const string SECTION_NAME = "Storage";

    public TimeSpan LockTimeout { get; set; } = TimeSpan.FromSeconds(5);

    public TimeSpan LockRetryDelay { get; set; } = TimeSpan.FromMilliseconds(50);

    public TimeSpan ProjectStoreRetryDelay { get; set; } = TimeSpan.FromMilliseconds(100);
}