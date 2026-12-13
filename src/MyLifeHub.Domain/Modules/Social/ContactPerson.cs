using MyLifeHub.Domain.Common;

namespace MyLifeHub.Domain.Modules.Social;

/// <summary>
/// Modül 3 (Hafta 3): Yakın çevre kişi kaydı (FR-SOS-01).
/// </summary>
public class ContactPerson : BaseEntity
{
    public string FullName { get; set; } = string.Empty;
    public string Relationship { get; set; } = string.Empty;
    public string? PrivateNotes { get; set; }
    public bool IsArchived { get; set; }
}

public enum ImportantDateRecurrence
{
    OneTime = 1,
    Yearly = 2
}

/// <summary>
/// FR-SOS-02 / FR-SOS-03: Kişiye bağlı doğum günü, yıldönümü veya önemli gün kaydı.
/// </summary>
public class ImportantDateRecord : BaseEntity
{
    public Guid ContactPersonId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateOnly Date { get; set; }
    public ImportantDateRecurrence Recurrence { get; set; } = ImportantDateRecurrence.Yearly;
    public int ReminderDaysBefore { get; set; } = 7;
    public Guid? LinkedCalendarEventId { get; set; }
}

/// <summary>
/// FR-SOS-04: Kişi ile ilişkili görüşme notu ve geçmiş etkinlik bağlantısı.
/// </summary>
public class MeetingNoteRecord : BaseEntity
{
    public Guid ContactPersonId { get; set; }
    public Guid? LinkedCalendarEventId { get; set; }
    public DateOnly MeetingDate { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
}
