using System.Globalization;

using Avalonia.Data.Converters;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Desktop.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Services;

internal sealed class TaskPresentationConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            PreparedTaskStatus status => WorkspaceBrowserViewModel.TaskStatusText(status),
            TaskPreparation preparation => WorkspaceBrowserViewModel.PreparationStatusText(preparation.Status) + " · "
                + string.Join(", ", preparation.Sources.Select(source => $"#{source.Issue.Number}")),
            _ => null,
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}