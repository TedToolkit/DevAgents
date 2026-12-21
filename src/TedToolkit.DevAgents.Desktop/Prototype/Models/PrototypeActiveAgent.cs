using CommunityToolkit.Mvvm.Input;

using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

internal sealed record PrototypeActiveAgent(string WorkspaceName, PrototypeTask Task, IRelayCommand Open);