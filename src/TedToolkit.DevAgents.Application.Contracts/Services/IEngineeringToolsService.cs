using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Contracts.Services;

public interface IEngineeringToolsService
{
    EngineeringToolStatus InspectPassenger();
}