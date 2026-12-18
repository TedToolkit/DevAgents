using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeStatusFilter(string name) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;
}