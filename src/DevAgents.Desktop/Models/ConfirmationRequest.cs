// -----------------------------------------------------------------------
// <copyright file="ConfirmationRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record ConfirmationRequest(string Title, string Message, string ConfirmLabel, string CancelLabel, bool IsDestructive);