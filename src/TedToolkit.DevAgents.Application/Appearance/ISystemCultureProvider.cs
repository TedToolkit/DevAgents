using System.Globalization;

namespace TedToolkit.DevAgents.Application.Appearance;

public interface ISystemCultureProvider
{
    CultureInfo CurrentUICulture { get; }
}