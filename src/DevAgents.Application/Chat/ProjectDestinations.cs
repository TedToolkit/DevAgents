// -----------------------------------------------------------------------
// <copyright file="ProjectDestinations.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Workspaces;

namespace DevAgents.Application.Chat;

internal sealed record ProjectDestinations(ProviderConnection[] Accounts, string[] Roots)
{
    internal static ProjectLaunchPlan? Parse(string response, ProjectDestination destination)
    {
        if (response.TrimStart() is not ['{', ..])
        {
            return null;
        }

        using var document = JsonDocument.Parse(response);
        if (!document.RootElement.TryGetProperty("project", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        var draft = value.Deserialize(ChatJsonContext.Default.ProjectDraft) ?? throw new InvalidDataException("Invalid project.");
        if (draft.Files?.Any(item => item is null || string.IsNullOrWhiteSpace(item.Path)
                || string.IsNullOrWhiteSpace(item.Content)) is not false
            || string.IsNullOrWhiteSpace(draft.Brief))
        {
            throw new InvalidDataException("Request a complete brief and starter files.");
        }

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in draft.Files)
        {
            var normalized = file.Content.ReplaceLineEndings("\n").TrimEnd() + "\n";
            if (!files.TryAdd(file.Path, normalized))
            {
                throw new InvalidDataException("The plan contains duplicate starter files.");
            }
        }

        if (files.Keys.All(path => path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("Request at least one implementation file alongside README.md.");
        }

        if (draft.Files.Count > 16 || files.Values.Sum(content => (long)content.Length) > 64000)
        {
            throw new InvalidDataException("Reduce the starter to 16 files and 64,000 characters.");
        }

        AddSetupFiles(files, draft);

        return new(destination.Account, destination.Root, destination.NamespacePath, destination.Name, destination.IsPrivate,
            draft.Brief, files, DefaultBranch: destination.DefaultBranch, RelativePath: destination.RelativePath);
    }

    private static void AddSetupFiles(Dictionary<string, string> files, ProjectDraft draft)
    {
        files.TryAdd("docs/product/README.md", "# Project brief\n\n" + draft.Brief.Trim() + "\n");
        files.TryAdd("docs/principles/README.md", "# Principles\n\nKeep changes small and verify observable behavior.\n");
        files.TryAdd("docs/architecture/README.md", "# Architecture\n\n" + string.Join("\n",
            files.Keys.Where(path => !path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).Select(path => "- `" + path + "`")) + "\n");
        files.TryAdd("docs/development/commits.md", "# Commits\n\nUse small, focused commits and record how each was verified.\n");
        files.TryAdd("docs/development/verification.md",
            "# Verification\n\nRun `pwsh -File build/verify.ps1` for repository checks. See README.md for application tests.\n");
        if (files.TryAdd(ProjectStarter.VERIFICATION_PATH, ProjectStarter.VERIFICATION_SCRIPT))
        {
            return;
        }

        throw new InvalidDataException("DevAgents supplies build/verify.ps1. Request a plan without that file.");
    }

    internal void ValidateDestination(ProjectDestination destination, AggregateChatScope scope)
    {
        var account = destination.Account;
        if (!Accounts.Contains(account) || !Roots.Contains(destination.Root, StringComparer.Ordinal)
            || !Path.IsPathFullyQualified(destination.Root) || !ValidSegment(destination.Name)
            || destination.Name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            || destination.NamespacePath.Split('/').Any(segment => !ValidSegment(segment))
            || (account.Provider == RepositoryPlatform.GitHub && destination.NamespacePath.Contains('/', StringComparison.Ordinal))
            || (scope.Provider is not null && scope.GroupPath is not null && scope.GroupPath != "local"
                && !string.Equals(scope.GroupPath, destination.NamespacePath, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Check the workspace, connected account, namespace and repository name.");
        }

        if (string.IsNullOrWhiteSpace(destination.RelativePath) || Path.IsPathRooted(destination.RelativePath))
        {
            throw new InvalidOperationException("Enter a checkout folder relative to the workspace.");
        }

        var segments = destination.RelativePath.Split('/');
        if (segments.Any(segment => !ValidSegment(segment)) || segments.Length > 6)
        {
            throw new InvalidOperationException("Choose a new relative folder inside the workspace, without links.");
        }

        var expected = Path.Combine(WorkspacePaths.NormalizeScopePath(destination.Root),
            destination.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (WorkspacePaths.Resolve(destination.Root, destination.RelativePath) != expected)
        {
            throw new InvalidOperationException("Choose a checkout inside the workspace without symbolic links.");
        }

        var branch = destination.DefaultBranch;
        if (string.IsNullOrWhiteSpace(branch) || branch.Length > 128 || branch == "HEAD"
            || branch.Contains("..", StringComparison.Ordinal)
            || branch.Split('/').Any(segment => !ValidSegment(segment) || segment.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Choose a valid initial branch such as main or development.");
        }
    }

    internal void Validate(ProjectLaunchPlan plan, AggregateChatScope scope)
    {
        ValidateDestination(plan.Destination, scope);
        if (!plan.Files.TryGetValue(ProjectStarter.VERIFICATION_PATH, out var script)
            || script != ProjectStarter.VERIFICATION_SCRIPT)
        {
            throw new InvalidDataException("Review a fresh plan with the built-in verification script.");
        }

        if (string.IsNullOrWhiteSpace(plan.Brief) || plan.Files.Count is < 2 or > 22 || !plan.Files.ContainsKey("README.md")
            || plan.Files.Values.Sum(content => (long)content.Length) > 72000)
        {
            throw new InvalidDataException("Request a smaller starter with a brief and README.md (16 files and 64,000 characters max).");
        }

        foreach (var (path, content) in plan.Files)
        {
            var segments = path.Split('/');
            if (segments.Length > 6 || path.Length > 160 || segments.Any(segment => !ValidSegment(segment))
                || string.IsNullOrWhiteSpace(content) || content.Contains('\0', StringComparison.Ordinal))
            {
                throw new InvalidDataException("Use nonempty text files and simple relative paths without hidden folders.");
            }
        }
    }

    private static bool ValidSegment(string segment)
    {
        if (segment.Length is < 1 or > 80 || !char.IsAsciiLetterOrDigit(segment[0]) || segment[^1] == '.'
            || segment.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_' or '.')))
        {
            return false;
        }

        var stem = segment.Split('.')[0].ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL")
            && !(stem.Length == 4 && stem[3] is >= '0' and <= '9' && stem[..3] is "COM" or "LPT");
    }

    internal static string Preview(ProjectLaunchPlan plan)
    {
        var visibility = plan.IsPrivate ? "Private" : "Public";
        var result = new StringBuilder()
            .AppendLine("## Review project creation")
            .AppendLine(plan.Brief)
            .AppendLine("Repository description: " + plan.CreationMarker)
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"- **{visibility}** · {plan.FullName} · `{plan.DefaultBranch}`")
            .AppendLine(CultureInfo.InvariantCulture, $"- Account: {plan.Account.LastKnownLogin} ({plan.Account.Provider})")
            .AppendLine("- Remote: `origin` · `" + plan.Destination.Remote + "`")
            .AppendLine(CultureInfo.InvariantCulture, $"- Checkout: `{plan.Checkout}`")
            .AppendLine("- Create the repository, verify with build/verify.ps1 with PowerShell 7 and publish the reviewed branch.")
            .AppendLine("- Checks: Git integrity, whitespace and JSON syntax. Application tests are listed in README.md.")
            .AppendLine("- Adjust the destination in the composer or revise the starter in Chat.");
        foreach (var (path, content) in plan.Files)
        {
            var fence = "```";
            while (content.Contains(fence, StringComparison.Ordinal))
            {
                fence += "`";
            }

            result.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"**{path}**")
                .AppendLine(fence).AppendLine(content).AppendLine(fence);
        }

        return result.ToString();
    }
}