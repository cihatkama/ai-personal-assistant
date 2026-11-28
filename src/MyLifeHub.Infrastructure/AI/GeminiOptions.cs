namespace MyLifeHub.Infrastructure.AI;

public sealed class GeminiOptions
{
    public const string SectionName = "Gemini";

    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gemini-3.8-flash";
    public List<string> FallbackModels { get; set; } =
    [
        "gemini-3.8-flash-lite",
        "gemini-2.5-flash-lite",
        "gemini-2.0-flash"
    ];
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
    public int PerAttemptTimeoutSeconds { get; set; } = 12;
    public int TotalBudgetSeconds { get; set; } = 25;
    public int TimeoutSeconds { get; set; } = 30;
}
