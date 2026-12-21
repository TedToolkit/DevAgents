using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record TaskPreparationItem(TaskPreparation Request, string SourceLabel);