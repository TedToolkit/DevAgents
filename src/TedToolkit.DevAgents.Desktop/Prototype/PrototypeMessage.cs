using Avalonia.Media;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeMessage(string Author, string Text)
{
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
                "Reviewer" => Brushes.MediumPurple,
                "Discovery agent" => Brushes.DarkOrange,
                "You" => Brushes.SlateGray,
                _ => Brushes.SteelBlue,
            };
        }
    }
}