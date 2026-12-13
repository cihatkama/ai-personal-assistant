using MyLifeHub.Domain.Modules.Calendar;
using MyLifeHub.Domain.Modules.Social;

namespace MyLifeHub.Application.Modules.Social;

public sealed record UpcomingImportantDateDto(
    Guid ImportantDateId,
    Guid ContactPersonId,
    string ContactFullName,
    string Relationship,
    string Title,
    DateOnly OccurrenceDate,
    int DaysRemaining,
    ImportantDateRecurrence Recurrence,
    int ReminderDaysBefore,
    bool IsNotificationDue,
    Guid? LinkedCalendarEventId);

public sealed record MeetingNoteViewDto(
    Guid Id,
    Guid ContactPersonId,
    string ContactName,
    Guid? LinkedCalendarEventId,
    string? LinkedEventTitle,
    DateOnly MeetingDate,
    string Title,
    string Notes);

public sealed record FreeTimeSlotDto(
    DateTimeOffset StartLocal,
    DateTimeOffset EndLocal,
    string Label);

public sealed record SocialDashboardDto(
    List<ContactPerson> ActiveContacts,
    List<ContactPerson> ArchivedContacts,
    List<UpcomingImportantDateDto> Upcoming30Days,
    List<UpcomingImportantDateDto> DueNotifications,
    List<MeetingNoteViewDto> MeetingNotes,
    List<CalendarEvent> AvailableEventsForLinking);

public sealed record SaveContactRequest(
    Guid? Id,
    string FullName,
    string Relationship,
    string? PrivateNotes);

public sealed record AddImportantDateRequest(
    Guid ContactPersonId,
    string Title,
    DateOnly Date,
    ImportantDateRecurrence Recurrence,
    int ReminderDaysBefore = 7);

public sealed record AddMeetingNoteRequest(
    Guid ContactPersonId,
    Guid? LinkedCalendarEventId,
    DateOnly MeetingDate,
    string Title,
    string Notes);

public sealed record MessageDraftResult(
    bool IsSuccess,
    string DraftText,
    string InfoMessage);

public sealed record SocialOperationResult(
    bool IsSuccess,
    string Message,
    Guid? CreatedEntityId = null);

public interface ISocialService
{
    Task<SocialDashboardDto> GetDashboardAsync(
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default);

    Task<List<UpcomingImportantDateDto>> GetOccurrencesInRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default);

    Task<SocialOperationResult> SaveContactAsync(
        SaveContactRequest request,
        CancellationToken cancellationToken = default);

    Task<SocialOperationResult> SetContactArchivedAsync(
        Guid contactId,
        bool isArchived,
        CancellationToken cancellationToken = default);

    Task<SocialOperationResult> AddImportantDateAsync(
        AddImportantDateRequest request,
        CancellationToken cancellationToken = default);

    Task<SocialOperationResult> AddMeetingNoteAsync(
        AddMeetingNoteRequest request,
        CancellationToken cancellationToken = default);

    Task<List<FreeTimeSlotDto>> SuggestFreeSlotsForImportantDateAsync(
        Guid importantDateId,
        int durationMinutes = 90,
        string? timeZoneId = null,
        CancellationToken cancellationToken = default);

    Task<SocialOperationResult> CreateMeetingFromSuggestionAsync(
        Guid importantDateId,
        DateTimeOffset startLocal,
        DateTimeOffset endLocal,
        string? title = null,
        string? location = null,
        CancellationToken cancellationToken = default);

    Task<MessageDraftResult> GenerateMessageDraftAsync(
        Guid contactId,
        string occasion,
        CancellationToken cancellationToken = default);

    Task<SocialOperationResult> LoadSampleDataAsync(
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default);
}
