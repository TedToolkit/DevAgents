// -----------------------------------------------------------------------
// <copyright file="RepositoryIssue.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RepositoryIssue(int Number, string Title, string Body, bool IsClosed, Uri WebUrl);