using CommunityToolkit.Mvvm.Input;

using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed record PrototypeActiveAgent(string WorkspaceName, PrototypeTask Task, IRelayCommand Open);