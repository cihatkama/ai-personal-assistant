using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MyLifeHub.Application.Modules.Social;

namespace MyLifeHub.Web.Controllers;

/// <summary>
/// Modül 3 (Hafta 3): Aile ve Sosyal Yaşam (FR-SOS-01 .. FR-SOS-06)
/// </summary>
[Authorize]
public class SocialController : Controller
{
    private readonly ISocialService _socialService;

    public SocialController(ISocialService socialService)
    {
        _socialService = socialService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(Guid? suggestForDateId = null, CancellationToken cancellationToken = default)
    {
        ViewData["ActiveTab"] = "Social";
        var model = await _socialService.GetDashboardAsync(null, cancellationToken);

        if (suggestForDateId.HasValue)
        {
            ViewData["SuggestedDateId"] = suggestForDateId.Value;
            ViewData["FreeSlots"] = await _socialService.SuggestFreeSlotsForImportantDateAsync(suggestForDateId.Value, 90, null, cancellationToken);
        }

        ViewData["Feedback"] = TempData["SocialFeedback"] as string;
        ViewData["IsError"] = TempData["SocialError"] as bool? ?? false;
        ViewData["MessageDraft"] = TempData["SocialMessageDraft"] as string;
        ViewData["MessageDraftInfo"] = TempData["SocialMessageDraftInfo"] as string;
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveContact(SaveContactRequest request, CancellationToken cancellationToken = default)
    {
        var res = await _socialService.SaveContactAsync(request, cancellationToken);
        TempData["SocialFeedback"] = res.Message;
        TempData["SocialError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ArchiveContact(Guid contactId, bool isArchived, CancellationToken cancellationToken = default)
    {
        var res = await _socialService.SetContactArchivedAsync(contactId, isArchived, cancellationToken);
        TempData["SocialFeedback"] = res.Message;
        TempData["SocialError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddImportantDate(AddImportantDateRequest request, CancellationToken cancellationToken = default)
    {
        var res = await _socialService.AddImportantDateAsync(request, cancellationToken);
        TempData["SocialFeedback"] = res.Message;
        TempData["SocialError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddMeetingNote(AddMeetingNoteRequest request, CancellationToken cancellationToken = default)
    {
        var res = await _socialService.AddMeetingNoteAsync(request, cancellationToken);
        TempData["SocialFeedback"] = res.Message;
        TempData["SocialError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateMeetingFromSlot(Guid importantDateId, DateTimeOffset startLocal, DateTimeOffset endLocal, string? title, string? location, CancellationToken cancellationToken = default)
    {
        var res = await _socialService.CreateMeetingFromSuggestionAsync(importantDateId, startLocal, endLocal, title, location, cancellationToken);
        TempData["SocialFeedback"] = res.Message;
        TempData["SocialError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateMessageDraft(Guid contactId, string occasion, CancellationToken cancellationToken = default)
    {
        var res = await _socialService.GenerateMessageDraftAsync(contactId, occasion, cancellationToken);
        TempData["SocialMessageDraft"] = res.DraftText;
        TempData["SocialMessageDraftInfo"] = res.InfoMessage;
        TempData["SocialError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LoadSample(CancellationToken cancellationToken = default)
    {
        var res = await _socialService.LoadSampleDataAsync(null, cancellationToken);
        TempData["SocialFeedback"] = res.Message;
        TempData["SocialError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }
}
