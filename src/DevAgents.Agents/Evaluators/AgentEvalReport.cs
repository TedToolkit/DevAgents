// -----------------------------------------------------------------------
// <copyright file="AgentEvalReport.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Evaluators;

public sealed record AgentEvalReport(
    string CaseId,
    bool Passed,
    double OverallScore,
    IReadOnlyList<AgentEvalCheck> Checks);