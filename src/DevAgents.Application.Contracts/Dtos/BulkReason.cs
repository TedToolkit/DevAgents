// -----------------------------------------------------------------------
// <copyright file="BulkReason.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public static class BulkReason
{
    public const string UNAVAILABLE = "bulk.Unavailable";

    public const string CLOSED = "bulk.Closed";

    public const string REFRESH = "bulk.Refresh";

    public const string LOADING = "bulk.Loading";

    public const string PREPARING = "bulk.Preparing";

    public const string COVERED = "bulk.Covered";

    public const string BRANCH = "bulk.Branch";

    public const string CONFIRMATION = "bulk.Confirmation";

    public const string PREREQUISITES = "bulk.Prerequisites";

    public const string STATE = "bulk.State";

    public const string CHANGED = "bulk.Changed";

    public const string DECLINED = "bulk.Declined";

    public const string PENDING = "bulk.Pending";

    public const string UNAUTHORIZED = "bulk.Unauthorized";

    public const string NO_RESULT = "bulk.NoResult";

    public const string FAILED = "bulk.Failed";
}