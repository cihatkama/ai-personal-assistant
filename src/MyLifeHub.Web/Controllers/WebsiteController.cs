using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Modules.Website;
using MyLifeHub.Web.Models;

namespace MyLifeHub.Web.Controllers;

/// <summary>
/// Modül 1 (Hafta 1): Web Sitesi ve AI Entegrasyonu (Site Stüdyosu + Ziyaretçi Görünümü)
/// FR-WEB-01 .. FR-WEB-08, NFR-GUV-01/02, NFR-GIZ-01/02
/// </summary>
[Authorize]
public class WebsiteController : Controller
{
    private readonly IWebsiteStudioService _studioService;
    private readonly IAiAssistantService _aiAssistantService;

    public WebsiteController(
        IWebsiteStudioService studioService,
        IAiAssistantService aiAssistantService)
    {
        _studioService = studioService;
        _aiAssistantService = aiAssistantService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        ViewData["ActiveTab"] = "Website";
        var state = await _studioService.GetStudioStateAsync(cancellationToken);

        var vm = WebsiteStudioViewModel.FromState(
            state,
            aiConfigured: _aiAssistantService.IsConfigured,
            feedbackMessage: TempData["WebsiteFeedback"] as string,
            isFeedbackError: TempData["WebsiteFeedbackError"] as bool? ?? false);

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveDraft(UpdateProfileDraftRequest request, CancellationToken cancellationToken)
    {
        var result = await _studioService.UpdateDraftAsync(request, cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(22 * 1024 * 1024)]
    public async Task<IActionResult> UploadCv(IFormFile? cvFile, CancellationToken cancellationToken)
    {
        if (cvFile is null || cvFile.Length == 0)
        {
            SetFeedback(new WebsiteOperationResult(false, "Lütfen yüklemek için bir PDF veya DOCX CV dosyası seçin."));
            return RedirectToAction(nameof(Index));
        }

        await using var stream = cvFile.OpenReadStream();
        var result = await _studioService.ImportCvAsync(stream, cvFile.FileName, cvFile.Length, cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> DownloadSourceCv(CancellationToken cancellationToken)
    {
        var result = await _studioService.OpenSourceCvAsync(cancellationToken);
        if (result is null)
        {
            return NotFound("Yüklenmiş kaynak CV dosyası bulunamadı.");
        }

        return File(result.ContentStream, result.ContentType, result.FileName);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSourceCv(CancellationToken cancellationToken)
    {
        var result = await _studioService.DeleteSourceCvAsync(cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LoadSampleCv(CancellationToken cancellationToken)
    {
        var result = await _studioService.LoadSampleCvAsync(cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleShareable(Guid recordId, bool isShareable, CancellationToken cancellationToken)
    {
        var result = await _studioService.ToggleShareableRecordAsync(recordId, isShareable, cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApplyShareable(Guid recordId, string? customTitle, string? customSummary, CancellationToken cancellationToken)
    {
        var result = await _studioService.ApplyShareableRecordToDraftAsync(recordId, customTitle, customSummary, cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddShareableRecord(CreateShareableRecordRequest request, CancellationToken cancellationToken)
    {
        var result = await _studioService.AddShareableRecordAsync(request, cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSelectedWork(AddSelectedWorkRequest request, CancellationToken cancellationToken)
    {
        var result = await _studioService.AddSelectedWorkAsync(request, cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditSelectedWork(EditSelectedWorkRequest request, CancellationToken cancellationToken)
    {
        var result = await _studioService.EditSelectedWorkAsync(request, cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleSelectedWork(Guid workId, bool isIncluded, CancellationToken cancellationToken)
    {
        var result = await _studioService.ToggleSelectedWorkAsync(workId, isIncluded, cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveSelectedWork(Guid workId, CancellationToken cancellationToken)
    {
        var result = await _studioService.RemoveSelectedWorkAsync(workId, cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Publish(bool explicitApproval, string? changeNote, CancellationToken cancellationToken)
    {
        if (!explicitApproval)
        {
            SetFeedback(new WebsiteOperationResult(false, "Yayınlama işlemi için açık onay kutusunu işaretlemeniz gerekir (FR-WEB-04)."));
            return RedirectToAction(nameof(Index));
        }

        var result = await _studioService.PublishDraftAsync(changeNote, cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unpublish(CancellationToken cancellationToken)
    {
        var result = await _studioService.UnpublishSiteAsync(cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RepublishVersion(int versionNumber, CancellationToken cancellationToken)
    {
        var result = await _studioService.RepublishVersionAsync(versionNumber, cancellationToken);
        SetFeedback(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet("/Website/VersionPreview/{versionNumber:int}")]
    public async Task<IActionResult> VersionPreview(int versionNumber, CancellationToken cancellationToken)
    {
        var version = await _studioService.GetPublishedVersionAsync(versionNumber, cancellationToken);
        if (version is null)
        {
            return NotFound(new { error = "Sürüm bulunamadı." });
        }

        return Ok(version);
    }

    [HttpPost("/Website/SuggestAi")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SuggestAi(CancellationToken cancellationToken)
    {
        var result = await _studioService.GetStudioImprovementSuggestionsAsync(cancellationToken);
        return Ok(new
        {
            isSuccess = result.IsSuccess,
            content = result.Content,
            errorMessage = result.ErrorMessage,
            model = result.ModelUsed
        });
    }

    /// <summary>
    /// FR-WEB-04 / FR-WEB-05 / FR-WEB-06: Herkese açık ziyaretçi görünümü (M4: no-store cache başlığı).
    /// </summary>
    [HttpGet("/p/{slug}")]
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Public(string slug, CancellationToken cancellationToken)
    {
        var live = await _studioService.GetLivePublishedSiteAsync(slug, cancellationToken);
        if (live is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return View("NotPublished", slug);
        }

        ViewData["AiConfigured"] = _aiAssistantService.IsConfigured;
        return View("Public", live);
    }

    /// <summary>
    /// FR-WEB-05 / FR-WEB-06: Yayıma özel genel CV indirme bağlantısı (M4: no-store).
    /// </summary>
    [HttpGet("/p/{slug}/cv")]
    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> DownloadPublicCv(string slug, CancellationToken cancellationToken)
    {
        var file = await _studioService.DownloadLivePublicCvAsync(slug, cancellationToken);
        if (file is null)
        {
            return NotFound("Yayıma özel CV şu anda erişime açık değil.");
        }

        return File(file.Content, file.ContentType, file.FileName);
    }

    public sealed record VisitorQuestionInput(string Question);

    /// <summary>
    /// FR-WEB-08 / NFR-GIZ-01 / K5: Ziyaretçi AI soru-cevap (IP bazlı hız sınırlı).
    /// </summary>
    [HttpPost("/api/public/site/{slug}/ask")]
    [AllowAnonymous]
    [EnableRateLimiting("VisitorAiPolicy")]
    public async Task<IActionResult> AskVisitorAi(string slug, [FromBody] VisitorQuestionInput input, CancellationToken cancellationToken)
    {
        if (input is null || string.IsNullOrWhiteSpace(input.Question))
        {
            return BadRequest(new { isSuccess = false, errorMessage = "Lütfen bir soru yazın." });
        }

        if (input.Question.Length > 500)
        {
            return BadRequest(new { isSuccess = false, errorMessage = "Soru en fazla 500 karakter olabilir." });
        }

        var result = await _studioService.AskVisitorAssistantAsync(slug, input.Question, cancellationToken);
        return Ok(new
        {
            isSuccess = result.IsSuccess,
            content = result.Content,
            errorMessage = result.ErrorMessage,
            model = result.ModelUsed
        });
    }

    private void SetFeedback(WebsiteOperationResult result)
    {
        TempData["WebsiteFeedback"] = result.Message;
        TempData["WebsiteFeedbackError"] = !result.IsSuccess;
    }
}
