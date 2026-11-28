namespace MyLifeHub.Application.Common.Interfaces;

public sealed record AiPromptRequest(
    string UserPrompt,
    string? SystemInstruction = null,
    IReadOnlyDictionary<string, string>? AllowedContextFields = null);

public sealed record AiPromptResponse(
    bool IsSuccess,
    string Content,
    string? ErrorMessage = null,
    string? ModelUsed = null);

public interface IAiAssistantService
{
    bool IsConfigured { get; }
    Task<AiPromptResponse> AskAsync(AiPromptRequest request, CancellationToken cancellationToken = default);
}
