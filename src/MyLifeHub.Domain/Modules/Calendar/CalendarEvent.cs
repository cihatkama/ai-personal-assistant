using MyLifeHub.Domain.Common;

namespace MyLifeHub.Domain.Modules.Calendar;

public enum EventCategory
{
    Work = 1,
    Family = 2,
    Personal = 3
}

/// <summary>
/// Modül 4 (Hafta 4): Ortak takvim etkinliği (İş, Aile, Kişisel) — FR-TAK-01..07.
/// </summary>
public class CalendarEvent : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
    public EventCategory Category { get; set; } = EventCategory.Work;
    public string? Location { get; set; }
    public string? Notes { get; set; }
    public int? ReminderMinutesBefore { get; set; } = 30;
    public DateTimeOffset? ReminderAtUtc { get; set; }
    public bool ReminderCancelled { get; set; }
    public bool IsArchivedToKnowledgeHub { get; set; }
    public Guid? LinkedArchiveItemId { get; set; }
    public Guid? LinkedContactPersonId { get; set; }
    public string? ExternalSourceName { get; set; }
    public string? ExternalEventId { get; set; }
}
