using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

internal sealed partial class PrototypeSetupQuestion(string title, string path, string prompt) : ObservableObject
{
    public string Title { get; } = title;

    public string Path { get; } = path;

    public string Prompt { get; } = prompt;

    [ObservableProperty]
    public partial string Answer { get; set; } = "Awaiting discussion";
}