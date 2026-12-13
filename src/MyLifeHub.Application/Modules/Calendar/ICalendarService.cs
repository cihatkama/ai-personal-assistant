using MyLifeHub.Domain.Modules.Calendar;

namespace MyLifeHub.Application.Modules.Calendar;

public sealed record CalendarEventViewDto(
    Guid Id,
    string Title,
    DateTimeOffset StartLocal,
    DateTimeOffset EndLocal,
    EventCategory Category,
    string CategoryLabel,
    string? Location,
    string? Notes,
    int? ReminderMinutesBefore,
    DateTimeOffset? ReminderLocal,
    bool ReminderCancelled,
    bool IsArchivedToKnowledgeHub,
    Guid? LinkedArchiveItemId,
    Guid? LinkedContactPersonId,
    string? ExternalSourceName);

public sealed record ConflictCheckResult(
    bool HasConflict,
    List<CalendarEventViewDto> ConflictingEvents,
    DateTimeOffset? SuggestedStartLocal,
    DateTimeOffset? SuggestedEndLocal);

public sealed record NaturalLanguageEventDraft(
    bool IsSuccess,
    string Title,
    DateTimeOffset StartLocal,
    DateTimeOffset EndLocal,
    EventCategory SuggestedCategory,
    string TimeZoneId,
    string? ErrorMessage = null);

public sealed record CalendarDashboardDto(
    DateOnly ReferenceDate,
    DateOnly WeekStartDate,
    DateOnly WeekEndDate,
    string ViewMode,
    EventCategory? CategoryFilter,
    string TimeZoneId,
    List<CalendarEventViewDto> Events,
    List<CalendarEventViewDto> UpcomingReminders,
    ConflictCheckResult? ActiveConflict);

public sealed record SaveCalendarEventRequest(
    Guid? Id,
    string Title,
    DateTimeOffset StartLocal,
    DateTimeOffset EndLocal,
    EventCategory Category,
    string? Location,
    string? Notes,
    int? ReminderMinutesBefore = 30,
    string? TimeZoneId = null,
    bool AllowConflict = false);

public sealed record CalendarOperationResult(
    bool IsSuccess,
    string Message,
    Guid? EventId = null,
    ConflictCheckResult? Conflict = null,
    Guid? LinkedArchiveItemId = null);

public interface ICalendarService
{
    Task<CalendarDashboardDto> GetCalendarViewAsync(
        DateOnly? referenceDate = null,
        string viewMode = "week",
        EventCategory? categoryFilter = null,
        string? timeZoneId = null,
        CancellationToken cancellationToken = default);

    Task<CalendarEventViewDto?> GetEventByIdAsync(
        Guid eventId,
        string? timeZoneId = null,
        CancellationToken cancellationToken = default);

    Task<ConflictCheckResult> CheckConflictsAndSuggestSlotAsync(
        DateTimeOffset startLocal,
        DateTimeOffset endLocal,
        Guid? excludeEventId = null,
        string? timeZoneId = null,
        CancellationToken cancellationToken = default);

    Task<CalendarOperationResult> SaveEventAsync(
        SaveCalendarEventRequest request,
        CancellationToken cancellationToken = default);

    Task<CalendarOperationResult> DeleteEventAsync(
        Guid eventId,
        CancellationToken cancellationToken = default);

    Task<NaturalLanguageEventDraft> ParseTurkishCommandAsync(
        string command,
        DateTimeOffset? referenceNowLocal = null,
        string? timeZoneId = null,
        CancellationToken cancellationToken = default);

    Task<CalendarOperationResult> ArchiveEventToKnowledgeHubAsync(
        Guid eventId,
        bool markAsShareable = false,
        string? collectionName = null,
        CancellationToken cancellationToken = default);

    Task<CalendarOperationResult> SyncExternalIcsAsync(
        string sourceName,
        string icsContent,
        CancellationToken cancellationToken = default);

    Task<CalendarOperationResult> LoadSampleDataAsync(
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default);
}
