// -----------------------------------------------------------------------
// <copyright file="RuntimeUsageRow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record RuntimeUsageRow(string Name, string Percentage, double Value, bool HasPercentage, string Detail);