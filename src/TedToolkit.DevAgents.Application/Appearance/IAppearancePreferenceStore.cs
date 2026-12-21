using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Appearance;

public interface IAppearancePreferenceStore
{
    AppearancePreference Read();

    void Write(AppearancePreference preference);
}