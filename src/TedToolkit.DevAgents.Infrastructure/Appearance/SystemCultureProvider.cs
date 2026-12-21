using System.Globalization;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Appearance;

namespace TedToolkit.DevAgents.Infrastructure.Appearance;

[Singleton<ISystemCultureProvider>]
internal sealed class SystemCultureProvider : ISystemCultureProvider
{
    public CultureInfo CurrentUICulture
    {
        get
        {
            return CultureInfo.CurrentUICulture;
        }
    }
}