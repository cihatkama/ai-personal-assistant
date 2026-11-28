using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MyLifeHub.Application.Common.Interfaces;

namespace MyLifeHub.Web.Controllers;

[Authorize]
[ApiController]
[Route("api/assistant")]
public sealed class AssistantApiController : ControllerBase
{
    private readonly IAiAssistantService _aiAssistantService;

    public AssistantApiController(IAiAssistantService aiAssistantService)
    {
        _aiAssistantService = aiAssistantService;
    }

    public sealed record AskInput(string Prompt, string? ModuleContext = null);

    [HttpGet("status")]
    public IActionResult GetStatus()
    {
        return Ok(new
        {
            configured = _aiAssistantService.IsConfigured,
            message = _aiAssistantService.IsConfigured
                ? "Google Gemini bağlantısı hazır."
                : "Gemini API anahtarı henüz tanımlanmamış (User Secrets üzerinden eklenebilir)."
        });
    }

    [HttpPost("ask")]
    public async Task<IActionResult> Ask([FromBody] AskInput input, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Prompt))
        {
            return BadRequest(new { error = "Lütfen bir soru yazın." });
        }

        var context = string.IsNullOrWhiteSpace(input.ModuleContext)
            ? null
            : new Dictionary<string, string> { ["AktifModül"] = input.ModuleContext };

        var response = await _aiAssistantService.AskAsync(
            new AiPromptRequest(input.Prompt, AllowedContextFields: context),
            cancellationToken);

        return Ok(new
        {
            isSuccess = response.IsSuccess,
            content = response.Content,
            errorMessage = response.ErrorMessage,
            model = response.ModelUsed
        });
    }
}
