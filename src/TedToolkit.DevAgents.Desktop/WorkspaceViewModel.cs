using System.Diagnostics.CodeAnalysis;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using JKToolKit.CodexSDK.AppServer.ThreadRead;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application;

namespace TedToolkit.DevAgents.Desktop;

[Transient]
[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "Activated by generated dependency injection registration.")]
internal sealed partial class WorkspaceViewModel(AgentWorkflow workflow, RepositoryCatalog repositories, IssueWorkflow issues)
    : ObservableObject
{
    [ObservableProperty]
    public partial RepositoryPlatform Platform { get; set; } = RepositoryPlatform.GitHub;

    [ObservableProperty]
    public partial string ApiAddress { get; set; } = RepositoryCatalog.DefaultApiAddress(RepositoryPlatform.GitHub);

    [ObservableProperty]
    public partial string Project { get; set; } = "";

    [ObservableProperty]
    public partial string CredentialVariable { get; set; } = "";

    [ObservableProperty]
    public partial string ConnectionStatus { get; set; } = "Not checked";

    [ObservableProperty]
    public partial string RepositoryStatus { get; set; } = "No repository inspected.";

    [ObservableProperty]
    public partial string WorkspaceDirectory { get; set; } = Environment.CurrentDirectory;

    [ObservableProperty]
    public partial string Prompt { get; set; } = "";

    [ObservableProperty]
    public partial string RunStatus { get; set; } = "Idle";

    [ObservableProperty]
    public partial string Output { get; set; } = "";

    [ObservableProperty]
    public partial string IssueStatus { get; set; } = "";

    public IReadOnlyList<RepositoryPlatform> Platforms { get; } = Enum.GetValues<RepositoryPlatform>();

    partial void OnPlatformChanged(RepositoryPlatform value)
    {
        ApiAddress = RepositoryCatalog.DefaultApiAddress(value);
    }

    [RelayCommand]
    private async Task CheckConnectionAsync(CancellationToken cancellationToken)
    {
        try
        {
            var account = await workflow.CheckConnectionAsync(cancellationToken).ConfigureAwait(true);
            ConnectionStatus = $"{account.Type}: Passenger and Codex are available.";
        }
        catch (Exception exception) when (exception is InvalidOperationException or TimeoutException or OperationCanceledException)
        {
            ConnectionStatus = exception.Message;
        }
    }

    [RelayCommand]
    private async Task InspectRepositoryAsync(CancellationToken cancellationToken)
    {
        try
        {
            var repository = await repositories.InspectAsync(Platform, ApiAddress, Project, CredentialVariable, cancellationToken)
                .ConfigureAwait(true);
            RepositoryStatus = $"{repository.Name} ({repository.DefaultBranch})";
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException or HttpRequestException
            or InvalidOperationException or OperationCanceledException)
        {
            RepositoryStatus = exception.Message;
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task AnalyzeAsync(CancellationToken cancellationToken)
    {
        RunStatus = "Running";
        Output = "";
        var receiving = true;
        var progress = new Progress<string>(delta =>
        {
            if (!receiving)
            {
                return;
            }

            Output += delta;
        });
        try
        {
            var result = await workflow.AnalyzeAsync(WorkspaceDirectory, Prompt, progress, cancellationToken)
                .ConfigureAwait(true);
            receiving = false;
            Output = result.FinalResponse ?? "";
            RunStatus = $"Turn {result.Status} · {result.Items.OfType<CodexThreadItemMcpToolCall>().Count()} MCP calls";
        }
        catch (OperationCanceledException)
        {
            RunStatus = cancellationToken.IsCancellationRequested ? "Canceled" : "Timed out";
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or InvalidOperationException
            or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            Output = exception.Message;
            RunStatus = "Failed";
        }
        finally
        {
            receiving = false;
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task CreateIssueAsync(CancellationToken cancellationToken)
    {
        IssueStatus = "Planning issue...";
        try
        {
            var repository = new RepositoryReference(Platform, new Uri(ApiAddress, UriKind.Absolute), Project, CredentialVariable);
            var result = await issues.CreateAsync(repository, WorkspaceDirectory, Prompt, cancellationToken).ConfigureAwait(true);
            IssueStatus = $"{(result.Created ? "Created" : "Reused")} #{result.Issue.Number}: {result.Issue.Title}";
            Output = $"{result.Issue.WebUrl}\n\n{result.Issue.Body}";
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException or HttpRequestException
            or InvalidOperationException or IOException or System.Text.Json.JsonException or OperationCanceledException)
        {
            IssueStatus = exception.Message;
        }
    }
}