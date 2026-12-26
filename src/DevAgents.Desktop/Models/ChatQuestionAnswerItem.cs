// -----------------------------------------------------------------------
// <copyright file="ChatQuestionAnswerItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record ChatQuestionAnswerItem(string Question, string Answer, bool ShowDivider);