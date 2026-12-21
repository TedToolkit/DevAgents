using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;

namespace TedToolkit.DevAgents.Application.EngineeringTools;

[Singleton<IEngineeringToolsService>]
public sealed class EngineeringToolsService(IEngineeringToolLocator locator) : IEngineeringToolsService
{
    public EngineeringToolStatus InspectPassenger()
    {
        var executable = locator.FindPassenger();
        return new(executable is not null, executable);
    }
}