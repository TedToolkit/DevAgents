// -----------------------------------------------------------------------
// <copyright file="WorkflowGuideNodeId.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal enum WorkflowGuideNodeId
{
    Validation = 0,

    Planning = 1,

    AcceptanceTest = 2,

    SliceTest = 3,

    SliceImplement = 4,

    SliceRefactor = 5,

    DocImplementation = 6,

    Investigation = 7,

    Verification = 8,

    Review = 9,

    Delivery = 10,

    ReportDelivery = 11,
}