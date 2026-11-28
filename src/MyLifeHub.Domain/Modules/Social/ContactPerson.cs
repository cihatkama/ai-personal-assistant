using MyLifeHub.Domain.Common;

namespace MyLifeHub.Domain.Modules.Social;

/// <summary>
/// Modül 3 (Hafta 3): Yakın çevre kişi ve önemli gün kaydı.
/// </summary>
public class ContactPerson : BaseEntity
{
    public string FullName { get; set; } = string.Empty;
    public string Relationship { get; set; } = string.Empty;
    public string? PrivateNotes { get; set; }
    public bool IsArchived { get; set; }
}
