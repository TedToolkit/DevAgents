using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Projects;

public interface IGitCheckoutInspector
{
    Task<GitCheckout> InspectAsync(string root, string checkout, CancellationToken cancellationToken);

    Task<GuidanceObservation> InspectGuidanceAsync(string checkout, string branch, string revision, CancellationToken cancellationToken);
}