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
/// Modül 5 (Hafta 5): Kişisel Bilgi Merkezi arşiv kaydı.
/// </summary>
public class ArchiveItem : BaseEntity
{
    public string Title { get; set; } = string.Empty;
    public ArchiveItemType ItemType { get; set; } = ArchiveItemType.Activity;
    public string CollectionName { get; set; } = "Genel";
    public DateOnly? EventStartDate { get; set; }
    public DateOnly? EventEndDate { get; set; }
    public string? Location { get; set; }
    public string? SourceFileName { get; set; }
    public string? ContentSummary { get; set; }
    public bool IsFavorite { get; set; }
}
