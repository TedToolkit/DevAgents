using Avalonia.Media;

using CommunityToolkit.Mvvm.Input;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

internal sealed record PrototypeMessage(string Author, string Text, string ActionLabel = "", IRelayCommand? Action = null)
{
    public bool HasAction
    {
        get
        {
            return Action is not null;
        }
    }

    public string Initial
    {
        get
        {
            return Author[..1];
        }
    }

    public IBrush RoleBrush
    {
        get
        {
            return Author switch
            {
                "Planner" => Brushes.CornflowerBlue,
                "Developer" => Brushes.SeaGreen,
                "Reviewer" or "PR/MR Reviewer" => Brushes.MediumPurple,
                "Discovery agent" => Brushes.DarkOrange,
                "Issue Author" => Brushes.DarkOrange,
                "You" => Brushes.SlateGray,
                _ => Brushes.SteelBlue,
            };
        }
    }
}