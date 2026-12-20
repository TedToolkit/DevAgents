using TedToolkit.DevAgents.Application.Contracts;

namespace TedToolkit.DevAgents.Application;

public interface IRuntimePreferenceStore
{
    RuntimePreference Read();

    void Write(RuntimePreference preference);
}