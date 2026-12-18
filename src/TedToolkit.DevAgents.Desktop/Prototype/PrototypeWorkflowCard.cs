using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeWorkflowCard(PrototypeWorkflowStep step, Action<PrototypeWorkflowStep> select) : ObservableObject
{
    public PrototypeWorkflowStep Step { get; } = step;

    public IRelayCommand Select { get; } = new RelayCommand(() => select(step));

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}