namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record RuntimeUsageRow(string Name, string Percentage, double Value, bool HasPercentage, string Detail);