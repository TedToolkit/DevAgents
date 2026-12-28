// -----------------------------------------------------------------------
// <copyright file="GitHubIssueRelationships.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using Octokit;

namespace DevAgents.Infrastructure.Workspaces;

internal sealed class GitHubIssueRelationships(IApiConnection api)
{
    private const string FRAGMENTS = """
        fragment Link on Issue {
          number title state url repository { name: nameWithOwner }
        }
        fragment Links on IssueConnection {
          nodes { ...Link }
          page: pageInfo { more: hasNextPage cursor: endCursor }
        }
        """;

    private const string QUERY = """
        query IssueRelationships($ids: [ID!]!) {
          nodes(ids: $ids) {
            ... on Issue {
              parent { ...Link }
              children: subIssues(first: 50) { ...Links }
              blockers: blockedBy(first: 50) { ...Links }
              blocking(first: 50) { ...Links }
            }
          }
        }
        """ + "\n" + FRAGMENTS;

    private static readonly Uri _endpoint = new("graphql", UriKind.Relative);

    private bool _unavailable;

    internal async Task PopulateAsync(GitHubProjectProvider.GitHubIssue[] sources,
        NativeIssue[] issues, CancellationToken cancellationToken)
    {
        var unavailable = new NativeIssueRelationships(null, [], [], [], false);
        for (var i = 0; i < issues.Length; i++)
        {
            issues[i] = issues[i] with { Relationships = unavailable, };
        }

        foreach (var batch in Enumerable.Range(0, sources.Length).Where(i => !string.IsNullOrEmpty(sources[i].NodeId)).Chunk(50))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ids = batch.Select(i => sources[i].NodeId!).ToArray();
            var response = await PostAsync(new { query = QUERY, variables = new { ids, }, }, cancellationToken)
                .ConfigureAwait(false);
            if (response?.Data?.Nodes is not { } nodes || nodes.Length != ids.Length)
            {
                return;
            }

            // GitHub returns one slot per requested node, including null for inaccessible Issues.
            for (var index = 0; index < nodes.Length; index++)
            {
                if (nodes[index] is not { } node)
                {
                    continue;
                }

                var target = batch[index];
                var links = await ReadAsync(ids[index], node, response.Errors is not { Length: > 0, }, cancellationToken)
                    .ConfigureAwait(false);
                issues[target] = issues[target] with { Relationships = links, };
            }
        }
    }

    private async Task<Response?> PostAsync(object payload, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_unavailable)
        {
            return null;
        }

        // Stop optional requests for this refresh, retaining pages and other Issues already received.
        try
        {
            return await api.Post<Response>(_endpoint, payload, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ApiException or HttpRequestException
            or System.Runtime.Serialization.SerializationException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            cancellationToken.ThrowIfCancellationRequested();
            _unavailable = true;
            return null;
        }
    }

    private async Task<NativeIssueRelationships> ReadAsync(string id, IssueNode node, bool complete,
        CancellationToken cancellationToken)
    {
        var parent = Map(node.Parent);
        complete &= node.Parent is null || parent is not null;
        var children = await CollectAsync(node.Children, "subIssues").ConfigureAwait(false);
        var blockers = await CollectAsync(node.Blockers, "blockedBy").ConfigureAwait(false);
        var blocking = await CollectAsync(node.Blocking, "blocking").ConfigureAwait(false);
        return new(parent, children, blockers, blocking, complete);

        async Task<IReadOnlyList<NativeIssueLink>> CollectAsync(ConnectionPage? connection, string field)
        {
            var links = new List<NativeIssueLink>();
            HashSet<string>? cursors = null;
            while (connection is { Nodes: { } items, Page.More: { } more, })
            {
                foreach (var item in items)
                {
                    if (Map(item) is { } link)
                    {
                        links.Add(link);
                    }
                    else
                    {
                        complete = false;
                    }
                }

                if (!more)
                {
                    return links;
                }

                if (connection.Page.Cursor is not { Length: > 0, } cursor || !(cursors ??= []).Add(cursor))
                {
                    break;
                }

                var query = $$"""
                    query MoreRelationships($id: ID!, $cursor: String!) {
                      node(id: $id) {
                        ... on Issue { next: {{field}}(first: 100, after: $cursor) { ...Links } }
                      }
                    }
                    """ + "\n" + FRAGMENTS;
                var response = await PostAsync(new { query, variables = new { id, cursor, }, }, cancellationToken)
                    .ConfigureAwait(false);
                complete &= response?.Errors is not { Length: > 0, };
                connection = response?.Data?.Node?.Next;
            }

            complete = false;
            return links;
        }
    }

    private static NativeIssueLink? Map(Link? link)
    {
        return link is { Number: > 0, Repository.Name: { Length: > 0, } repository, State: "OPEN" or "CLOSED", Title: { } title, }
            && Uri.TryCreate(link.Url, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps && url.UserInfo.Length == 0
            ? new(repository, link.Number, title, link.State == "OPEN" ? "open" : "closed", url) : null;
    }

    internal sealed class Response
    {
        public GraphData? Data { get; set; }

        public object[]? Errors { get; set; }
    }

    internal sealed class GraphData
    {
        public IssueNode?[]? Nodes { get; set; }

        public IssueNode? Node { get; set; }
    }

    internal sealed class IssueNode
    {
        public Link? Parent { get; set; }

        public ConnectionPage? Children { get; set; }

        public ConnectionPage? Blockers { get; set; }

        public ConnectionPage? Blocking { get; set; }

        public ConnectionPage? Next { get; set; }
    }

    internal sealed class ConnectionPage
    {
        public Link?[]? Nodes { get; set; }

        public PageInfo? Page { get; set; }
    }

    internal sealed class PageInfo
    {
        public bool? More { get; set; }

        public string? Cursor { get; set; }
    }

    internal sealed class Link
    {
        public int Number { get; set; }

        public string? Title { get; set; }

        public string? State { get; set; }

        public string? Url { get; set; }

        public RepositoryName? Repository { get; set; }
    }

    internal sealed class RepositoryName
    {
        public string? Name { get; set; }
    }
}