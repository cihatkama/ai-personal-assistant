using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MyLifeHub.Application.Modules.Knowledge;
using MyLifeHub.Domain.Modules.Knowledge;

namespace MyLifeHub.Web.Controllers;

/// <summary>
/// Modül 5 (Hafta 5): Kişisel Bilgi Merkezi (FR-BIL-01 .. FR-BIL-09)
/// </summary>
[Authorize]
public class KnowledgeController : Controller
{
    private readonly IKnowledgeService _knowledgeService;

    public KnowledgeController(IKnowledgeService knowledgeService)
    {
        _knowledgeService = knowledgeService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        string? query = null,
        ArchiveItemType? itemType = null,
        string? collection = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        bool favoritesOnly = false,
        Guid? previewId = null,
        CancellationToken cancellationToken = default)
    {
        ViewData["ActiveTab"] = "Knowledge";
        var filter = new KnowledgeFilterRequest(query, itemType, collection, fromDate, toDate, favoritesOnly);
        var model = await _knowledgeService.GetDashboardAsync(filter, cancellationToken);

        if (TempData["NaturalSearchJson"] is string searchJson)
        {
            ViewData["NaturalSearch"] = JsonSerializer.Deserialize<NaturalSearchResponse>(searchJson);
        }

        if (TempData["CrossModuleAiJson"] is string aiJson)
        {
            ViewData["CrossModuleAi"] = JsonSerializer.Deserialize<CrossModuleAiResponse>(aiJson);
        }

        if (previewId.HasValue)
        {
            ViewData["PreviewResult"] = await _knowledgeService.PreviewDocumentAsync(previewId.Value, cancellationToken);
            ViewData["PreviewItemId"] = previewId.Value;
        }
        else if (model.Items.Count > 0)
        {
            ViewData["PreviewResult"] = await _knowledgeService.PreviewDocumentAsync(model.Items[0].Id, cancellationToken);
            ViewData["PreviewItemId"] = model.Items[0].Id;
        }

        ViewData["Feedback"] = TempData["KnowledgeFeedback"] as string;
        ViewData["IsError"] = TempData["KnowledgeError"] as bool? ?? false;
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(22 * 1024 * 1024)]
    public async Task<IActionResult> SaveItem(SaveArchiveItemRequest request, IFormFile? attachmentFile, CancellationToken cancellationToken = default)
    {
        Stream? stream = null;
        if (attachmentFile is not null && attachmentFile.Length > 0)
        {
            stream = attachmentFile.OpenReadStream();
        }

        try
        {
            var res = await _knowledgeService.SaveItemAsync(
                request,
                stream,
                attachmentFile?.FileName,
                attachmentFile?.Length ?? 0,
                cancellationToken);

            TempData["KnowledgeFeedback"] = res.Message;
            TempData["KnowledgeError"] = !res.IsSuccess;
        }
        finally
        {
            if (stream is not null) await stream.DisposeAsync();
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NaturalSearch(string nlQuery, CancellationToken cancellationToken = default)
    {
        var result = await _knowledgeService.SearchNaturalLanguageAsync(nlQuery, null, cancellationToken);
        TempData["NaturalSearchJson"] = JsonSerializer.Serialize(result);
        return RedirectToAction(nameof(Index), new { previewId = result.PrimaryHit?.ArchiveItemId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AskCrossModule(string crossQuestion, CancellationToken cancellationToken = default)
    {
        var result = await _knowledgeService.AskCrossModuleAssistantAsync(crossQuestion, cancellationToken);
        TempData["CrossModuleAiJson"] = JsonSerializer.Serialize(result);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleFavorite(Guid id, CancellationToken cancellationToken = default)
    {
        var res = await _knowledgeService.ToggleFavoriteAsync(id, cancellationToken);
        TempData["KnowledgeFeedback"] = res.Message;
        TempData["KnowledgeError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index), new { previewId = id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleShareable(Guid id, CancellationToken cancellationToken = default)
    {
        var res = await _knowledgeService.ToggleShareableAsync(id, cancellationToken);
        TempData["KnowledgeFeedback"] = res.Message;
        TempData["KnowledgeError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index), new { previewId = id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteItem(Guid id, CancellationToken cancellationToken = default)
    {
        var res = await _knowledgeService.DeleteItemAsync(id, cancellationToken);
        TempData["KnowledgeFeedback"] = res.Message;
        TempData["KnowledgeError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAttachment(Guid id, CancellationToken cancellationToken = default)
    {
        var res = await _knowledgeService.DeleteAttachmentOnlyAsync(id, cancellationToken);
        TempData["KnowledgeFeedback"] = res.Message;
        TempData["KnowledgeError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index), new { previewId = id });
    }

    [HttpGet]
    public async Task<IActionResult> DownloadAttachment(Guid id, CancellationToken cancellationToken = default)
    {
        var file = await _knowledgeService.DownloadAttachmentAsync(id, cancellationToken);
        if (file is null)
        {
            return NotFound("Belge silinmiş veya bu belgeye erişim yetkiniz yok.");
        }

        return File(file.Value.Stream, file.Value.ContentType, file.Value.FileName);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LoadSample(CancellationToken cancellationToken = default)
    {
        var res = await _knowledgeService.LoadSampleDataAsync(cancellationToken);
        TempData["KnowledgeFeedback"] = res.Message;
        TempData["KnowledgeError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }
}
