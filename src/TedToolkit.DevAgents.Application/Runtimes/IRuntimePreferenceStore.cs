using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Runtimes;

public interface IRuntimePreferenceStore
{
    RuntimePreference Read();

    void Write(RuntimePreference preference);
}