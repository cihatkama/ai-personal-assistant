using MyLifeHub.Domain.Common;

namespace MyLifeHub.Domain.Modules.Website;

/// <summary>
/// Modül 1 (Hafta 1): Site Stüdyosu profesyonel profil taslağı ve yayın sürümü.
/// </summary>
public class ProfileDraft : BaseEntity
{
    public string FullName { get; set; } = string.Empty;
    public string ProfessionalTitle { get; set; } = string.Empty;
    public string Biography { get; set; } = string.Empty;
    public string PublicSlug { get; set; } = "cihat-kama";
    public bool IsPublished { get; set; }
    public int VersionNumber { get; set; } = 1;
    public DateTimeOffset? PublishedAtUtc { get; set; }

    public List<EducationEntry> Education { get; set; } = [];
    public List<ExperienceEntry> Experiences { get; set; } = [];
    public List<string> Skills { get; set; } = [];
    public List<SelectedWorkItem> SelectedWorks { get; set; } = [];

    public string? SourceCvFileName { get; set; }
    public string? SourceCvStoredPath { get; set; }
    public DateTimeOffset? SourceCvUploadedAtUtc { get; set; }

    public ContactSettings Contact { get; set; } = new();
    public AiSharingSettings AiSharing { get; set; } = new();
    public string? PrivatePhone { get; set; }
    public string? PrivateHomeAddress { get; set; }
}

public sealed class EducationEntry
{
    public string Institution { get; set; } = string.Empty;
    public string Degree { get; set; } = string.Empty;
    public string Period { get; set; } = string.Empty;
}

public sealed class ExperienceEntry
{
    public string Role { get; set; } = string.Empty;
    public string Organization { get; set; } = string.Empty;
    public string Period { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
}

public sealed class SelectedWorkItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Category { get; set; } = "Seçili çalışma";
    public string DateLabel { get; set; } = string.Empty;
    public string? SourceReference { get; set; }
    public string? SourceUrl { get; set; }
    public bool IsIncludedInPublic { get; set; } = true;
}

public sealed class ContactSettings
{
    public bool ShowEmail { get; set; }
    public string PublicEmail { get; set; } = string.Empty;
    public bool ShowLinkedIn { get; set; } = true;
    public string LinkedInUrl { get; set; } = string.Empty;
    public bool ShowCity { get; set; } = true;
    public string City { get; set; } = "Ankara, Türkiye";
    public bool IncludePublicCvDownload { get; set; } = true;
}

/// <summary>
/// NFR-GIZ-01: Kullanıcının harici yapay zekâ sağlayıcısı ile paylaşmayı açıkça onayladığı alanlar.
/// </summary>
public sealed class AiSharingSettings
{
    public bool ShareBiography { get; set; } = true;
    public bool ShareExperiences { get; set; } = true;
    public bool ShareEducation { get; set; } = true;
    public bool ShareSkills { get; set; } = true;
    public bool ShareSelectedWorks { get; set; } = true;
    public bool SharePublicContact { get; set; } = true;
}

public sealed class ShareableSourceRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string RecordType { get; set; } = "Konuşma / Çalıştay";
    public string DateLabel { get; set; } = string.Empty;
    public string RawDescription { get; set; } = string.Empty;
    public string SuggestedHeadline { get; set; } = string.Empty;
    public string SuggestedSummary { get; set; } = string.Empty;
    public string SourceLink { get; set; } = string.Empty;
    public bool IsShareable { get; set; } = true;
    public bool IsAppliedToDraft { get; set; }
}

public sealed class PublishedSiteVersion
{
    public int VersionNumber { get; set; }
    public DateTimeOffset PublishedAtUtc { get; set; }
    public string? ChangeNote { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string ProfessionalTitle { get; set; } = string.Empty;
    public string Biography { get; set; } = string.Empty;
    public string PublicSlug { get; set; } = string.Empty;
    public List<EducationEntry> Education { get; set; } = [];
    public List<ExperienceEntry> Experiences { get; set; } = [];
    public List<string> Skills { get; set; } = [];
    public List<SelectedWorkItem> SelectedWorks { get; set; } = [];
    public ContactSettings Contact { get; set; } = new();
    public AiSharingSettings AiSharing { get; set; } = new();
}

public sealed class WebsiteStudioState
{
    public string OwnerUserId { get; set; } = "default-user";
    public ProfileDraft Draft { get; set; } = new();
    public bool IsSitePublished { get; set; }
    public int? ActivePublishedVersionNumber { get; set; }
    public List<PublishedSiteVersion> PublishedVersions { get; set; } = [];
    public List<ShareableSourceRecord> ShareableRecords { get; set; } = [];
}
