using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MyLifeHub.Application.Modules.Calendar;
using MyLifeHub.Domain.Modules.Calendar;

namespace MyLifeHub.Web.Controllers;

/// <summary>
/// Modül 4 (Hafta 4): Takvim ve Aktivite Planlama (FR-TAK-01 .. FR-TAK-07)
/// </summary>
[Authorize]
public class CalendarController : Controller
{
    private readonly ICalendarService _calendarService;

    public CalendarController(ICalendarService calendarService)
    {
        _calendarService = calendarService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(
        DateOnly? date = null,
        string view = "week",
        EventCategory? category = null,
        string? timeZoneId = null,
        CancellationToken cancellationToken = default)
    {
        ViewData["ActiveTab"] = "Calendar";
        var model = await _calendarService.GetCalendarViewAsync(date, view, category, timeZoneId, cancellationToken);

        if (TempData["CalendarNlDraftJson"] is string draftJson)
        {
            ViewData["NlDraft"] = JsonSerializer.Deserialize<NaturalLanguageEventDraft>(draftJson);
        }

        if (TempData["CalendarConflictJson"] is string conflictJson)
        {
            ViewData["ConflictInfo"] = JsonSerializer.Deserialize<ConflictCheckResult>(conflictJson);
        }

        ViewData["Feedback"] = TempData["CalendarFeedback"] as string;
        ViewData["IsError"] = TempData["CalendarError"] as bool? ?? false;
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveEvent(
        Guid? id,
        string title,
        DateTime startLocal,
        DateTime endLocal,
        EventCategory category,
        string? location,
        string? notes,
        int? reminderMinutesBefore = 30,
        string? timeZoneId = null,
        bool allowConflict = false,
        CancellationToken cancellationToken = default)
    {
        var tz = string.IsNullOrWhiteSpace(timeZoneId)
            ? TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")
            : TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

        var startOffset = new DateTimeOffset(startLocal, tz.GetUtcOffset(startLocal));
        var endOffset = new DateTimeOffset(endLocal, tz.GetUtcOffset(endLocal));

        var res = await _calendarService.SaveEventAsync(
            new SaveCalendarEventRequest(id, title, startOffset, endOffset, category, location, notes, reminderMinutesBefore, tz.Id, allowConflict),
            cancellationToken);

        TempData["CalendarFeedback"] = res.Message;
        TempData["CalendarError"] = !res.IsSuccess;
        if (res.Conflict is not null)
        {
            TempData["CalendarConflictJson"] = JsonSerializer.Serialize(res.Conflict);
        }

        return RedirectToAction(nameof(Index), new { date = DateOnly.FromDateTime(startLocal), timeZoneId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteEvent(Guid eventId, DateOnly? date = null, string? timeZoneId = null, CancellationToken cancellationToken = default)
    {
        var res = await _calendarService.DeleteEventAsync(eventId, cancellationToken);
        TempData["CalendarFeedback"] = res.Message;
        TempData["CalendarError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index), new { date, timeZoneId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ParseCommand(string command, string? timeZoneId = null, CancellationToken cancellationToken = default)
    {
        var draft = await _calendarService.ParseTurkishCommandAsync(command, null, timeZoneId, cancellationToken);
        if (!draft.IsSuccess)
        {
            TempData["CalendarFeedback"] = draft.ErrorMessage;
            TempData["CalendarError"] = true;
        }
        else
        {
            TempData["CalendarNlDraftJson"] = JsonSerializer.Serialize(draft);
            TempData["CalendarFeedback"] = $"Türkçe komut çözümlendi: '{draft.Title}' — {draft.StartLocal:dd.MM.yyyy HH:mm}.";
            TempData["CalendarError"] = false;
        }

        return RedirectToAction(nameof(Index), new { timeZoneId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ArchiveToKnowledge(Guid eventId, bool markAsShareable = false, DateOnly? date = null, CancellationToken cancellationToken = default)
    {
        var res = await _calendarService.ArchiveEventToKnowledgeHubAsync(eventId, markAsShareable, null, cancellationToken);
        TempData["CalendarFeedback"] = res.Message;
        TempData["CalendarError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index), new { date });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SyncIcs(string sourceName, string? icsText, IFormFile? icsFile, CancellationToken cancellationToken = default)
    {
        var content = icsText ?? string.Empty;
        if (icsFile is not null && icsFile.Length > 0)
        {
            using var sr = new StreamReader(icsFile.OpenReadStream());
            content = await sr.ReadToEndAsync(cancellationToken);
        }

        var res = await _calendarService.SyncExternalIcsAsync(sourceName, content, cancellationToken);
        TempData["CalendarFeedback"] = res.Message;
        TempData["CalendarError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LoadSample(CancellationToken cancellationToken = default)
    {
        var res = await _calendarService.LoadSampleDataAsync(null, cancellationToken);
        TempData["CalendarFeedback"] = res.Message;
        TempData["CalendarError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }
}
