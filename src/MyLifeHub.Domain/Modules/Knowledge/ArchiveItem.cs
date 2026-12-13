using MyLifeHub.Domain.Common;

namespace MyLifeHub.Domain.Modules.Knowledge;

public enum ArchiveItemType
{
    Activity = 1,
    Document = 2,
    Note = 3,
    Link = 4
}

/// <summary>
/// Modül 5 (Hafta 5): Kişisel Bilgi Merkezi arşiv kaydı — FR-BIL-01..09.
/// </summary>
public class ArchiveItem : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public ArchiveItemType ItemType { get; set; } = ArchiveItemType.Activity;
    public string CollectionName { get; set; } = "Genel";
    public DateOnly? EventStartDate { get; set; }
    public DateOnly? EventEndDate { get; set; }
    public string? Location { get; set; }
    public string? RelatedPeople { get; set; }
    public string? SourceFileName { get; set; }
    public string? SourceStoredPath { get; set; }
    public string? SourceUrl { get; set; }
    public int? SourcePageNumber { get; set; } = 1;
    public string? ContentSummary { get; set; }
    public string? OcrExtractedText { get; set; }
    public Guid? LinkedCalendarEventId { get; set; }
    public Guid? LinkedContactPersonId { get; set; }
    public bool IsFavorite { get; set; }
    public bool IsShareable { get; set; }
}
