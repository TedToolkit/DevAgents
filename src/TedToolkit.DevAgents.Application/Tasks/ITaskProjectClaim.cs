namespace TedToolkit.DevAgents.Application.Tasks;

public interface ITaskProjectClaim : IAsyncDisposable
{
    TaskProjectData Data { get; }

    Task WriteAsync(TaskProjectData data, CancellationToken cancellationToken);

    Task AdmitAsync(VerifiedTaskAdmission admission, CancellationToken cancellationToken);
}