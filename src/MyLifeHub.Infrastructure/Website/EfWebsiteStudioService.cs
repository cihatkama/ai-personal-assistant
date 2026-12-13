using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Application.Modules.Website;
using MyLifeHub.Domain.Modules.Website;
using MyLifeHub.Infrastructure.Persistence;

namespace MyLifeHub.Infrastructure.Website;

/// <summary>
/// Modül 1 (FR-WEB-01 .. FR-WEB-08): EF Core SQLite kalıcılık, kullanıcı bazlı izolasyon (NFR-GUV-01),
/// atomik transaction bütünlüğü (NFR-BUT-01), gizlilik temizliği (NFR-GIZ-01/02) ve AI entegrasyonu.
/// </summary>
public sealed partial class EfWebsiteStudioService : IWebsiteStudioService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    private readonly MyLifeHubDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly ICvParserService _cvParser;
    private readonly IFileStorageService _fileStorage;
    private readonly IPublicCvGenerator _publicCvGenerator;
    private readonly IAiAssistantService _aiAssistant;
    private readonly UserProfileOptions _userProfile;

    public EfWebsiteStudioService(
        MyLifeHubDbContext db,
        ICurrentUserService currentUser,
        ICvParserService cvParser,
        IFileStorageService fileStorage,
        IPublicCvGenerator publicCvGenerator,
        IAiAssistantService aiAssistant,
        IOptions<UserProfileOptions> userProfile)
    {
        _db = db;
        _currentUser = currentUser;
        _cvParser = cvParser;
        _fileStorage = fileStorage;
        _publicCvGenerator = publicCvGenerator;
        _aiAssistant = aiAssistant;
        _userProfile = userProfile.Value;
    }

    public async Task<WebsiteStudioState> GetStudioStateAsync(CancellationToken cancellationToken = default)
    {
        var (_, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);

        // KT-02: Modül 5'te (Kişisel Bilgi Merkezi) 'Paylaşılabilir' işaretlenen kayıtları otomatik yayın önerisi olarak bağla
        var ownerId = _currentUser.UserId;
        var shareableArchives = await _db.ArchiveItems
            .AsNoTracking()
            .Where(a => a.OwnerUserId == ownerId && !a.IsDeleted && a.IsShareable)
            .OrderByDescending(a => a.EventStartDate)
            .ToListAsync(cancellationToken);

        foreach (var arch in shareableArchives)
        {
            var alreadyExists = state.ShareableRecords.Any(r =>
                r.Id == arch.Id || string.Equals(r.Title, arch.Title, StringComparison.OrdinalIgnoreCase));
            if (alreadyExists) continue;

            var dateLabel = arch.EventStartDate?.ToString("MMMM yyyy", new CultureInfo("tr-TR")) ?? "Güncel";
            state.ShareableRecords.Insert(0, new ShareableSourceRecord
            {
                Id = arch.Id,
                Title = arch.Title,
                RecordType = arch.CollectionName,
                DateLabel = dateLabel,
                RawDescription = arch.ContentSummary ?? arch.Title,
                SuggestedHeadline = $"{arch.Title} — {arch.CollectionName} Güncellemesi",
                SuggestedSummary = arch.ContentSummary ?? $"{dateLabel} dönemine ait paylaşılabilir çalışma.",
                SourceLink = $"/Knowledge?highlight={arch.Id}",
                IsShareable = true,
                IsAppliedToDraft = state.Draft.SelectedWorks.Any(w =>
                    string.Equals(w.SourceReference, arch.Title, StringComparison.OrdinalIgnoreCase))
            });
        }

        return Clone(state);
    }

    public async Task<WebsiteOperationResult> UpdateDraftAsync(UpdateProfileDraftRequest request, CancellationToken cancellationToken = default)
    {
        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var draft = state.Draft;

        draft.FullName = request.FullName.Trim();
        draft.ProfessionalTitle = request.ProfessionalTitle.Trim();
        draft.Biography = request.Biography.Trim();
        draft.PublicSlug = NormalizeSlug(request.PublicSlug, draft.FullName);
        draft.Education = ParseEducationText(request.EducationText);
        draft.Experiences = ParseExperiencesText(request.ExperiencesText);
        draft.Skills = ParseSkillsText(request.SkillsText);
        draft.Contact = new ContactSettings
        {
            ShowEmail = request.ShowEmail,
            PublicEmail = request.PublicEmail.Trim(),
            ShowLinkedIn = request.ShowLinkedIn,
            LinkedInUrl = request.LinkedInUrl.Trim(),
            ShowCity = request.ShowCity,
            City = request.City.Trim(),
            IncludePublicCvDownload = request.IncludePublicCvDownload
        };
        draft.AiSharing = new AiSharingSettings
        {
            ShareBiography = request.ShareBiography,
            ShareExperiences = request.ShareExperiences,
            ShareEducation = request.ShareEducation,
            ShareSkills = request.ShareSkills,
            ShareSelectedWorks = request.ShareSelectedWorks,
            SharePublicContact = request.SharePublicContact
        };
        draft.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await SaveRecordAsync(record, state, cancellationToken);
        return new WebsiteOperationResult(true, "Profil taslağı kaydedildi. Ziyaretçi görünümü yalnızca açık onayınızla güncellenir.");
    }

    public async Task<WebsiteOperationResult> ImportCvAsync(
        Stream fileStream,
        string fileName,
        long fileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        using var buffer = new MemoryStream();
        await fileStream.CopyToAsync(buffer, cancellationToken);
        buffer.Position = 0;

        var parseResult = await _cvParser.ParseAsync(buffer, fileName, fileSizeBytes, cancellationToken);
        if (!parseResult.IsSuccess)
        {
            return new WebsiteOperationResult(false, parseResult.ErrorMessage ?? "CV ayrıştırılamadı.");
        }

        buffer.Position = 0;
        var uploadResult = await _fileStorage.SaveAsync(buffer, fileName, fileSizeBytes, "website-cv", cancellationToken);
        if (!uploadResult.IsSuccess)
        {
            return new WebsiteOperationResult(false, uploadResult.ErrorMessage ?? "Kaynak CV kaydedilemedi.");
        }

        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var draft = state.Draft;
        var oldStoredPath = draft.SourceCvStoredPath;

        draft.FullName = parseResult.FullName ?? string.Empty;
        draft.ProfessionalTitle = parseResult.ProfessionalTitle ?? string.Empty;
        draft.Biography = parseResult.Biography ?? string.Empty;
        draft.Education = parseResult.Education ?? [];
        draft.Experiences = parseResult.Experiences ?? [];
        draft.Skills = parseResult.Skills ?? [];
        draft.PublicSlug = NormalizeSlug(draft.PublicSlug, draft.FullName);

        // FR-WEB-05 & Ö3: Özel telefon/ev adresi izole tutulur; CV'den gelen e-posta kullanıcı açıkça açana kadar gizli kalır
        draft.PrivatePhone = parseResult.DetectedPrivatePhone;
        draft.PrivateHomeAddress = parseResult.DetectedPrivateAddress;
        if (!string.IsNullOrWhiteSpace(parseResult.DetectedEmail))
        {
            draft.Contact.PublicEmail = parseResult.DetectedEmail;
            draft.Contact.ShowEmail = false;
        }

        draft.SourceCvFileName = Path.GetFileName(fileName);
        draft.SourceCvStoredPath = uploadResult.StoredRelativePath;
        draft.SourceCvUploadedAtUtc = DateTimeOffset.UtcNow;
        draft.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await SaveRecordAsync(record, state, cancellationToken);

        // NFR-GIZ-02 (K4): Yeni CV yüklendiğinde eski özel CV dosyasını diskten hemen sil
        if (!string.IsNullOrWhiteSpace(oldStoredPath) &&
            !string.Equals(oldStoredPath, uploadResult.StoredRelativePath, StringComparison.OrdinalIgnoreCase))
        {
            await _fileStorage.DeleteAsync(oldStoredPath, cancellationToken);
        }

        var privacyNote = (!string.IsNullOrWhiteSpace(draft.PrivatePhone) || !string.IsNullOrWhiteSpace(draft.PrivateHomeAddress))
            ? " Özel telefon/ev adresi genel yayından hariç tutuldu ve e-posta gösterimi güvenlik için kapatıldı."
            : string.Empty;

        return new WebsiteOperationResult(true, $"'{draft.SourceCvFileName}' başarıyla ayrıştırıldı ve taslağa aktarıldı.{privacyNote}");
    }

    public async Task<WebsiteOperationResult> DeleteSourceCvAsync(CancellationToken cancellationToken = default)
    {
        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var oldPath = state.Draft.SourceCvStoredPath;

        state.Draft.SourceCvFileName = null;
        state.Draft.SourceCvStoredPath = null;
        state.Draft.SourceCvUploadedAtUtc = null;
        state.Draft.PrivatePhone = null;
        state.Draft.PrivateHomeAddress = null;
        state.Draft.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await SaveRecordAsync(record, state, cancellationToken);
        await _fileStorage.DeleteAsync(oldPath, cancellationToken);

        return new WebsiteOperationResult(true, "Kaynak CV dosyası ve özel telefon/adres alanları kalıcı olarak silindi (NFR-GIZ-02).");
    }

    public async Task<SourceCvDownloadResult?> OpenSourceCvAsync(CancellationToken cancellationToken = default)
    {
        var (_, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(state.Draft.SourceCvStoredPath) || string.IsNullOrWhiteSpace(state.Draft.SourceCvFileName))
        {
            return null;
        }

        var stream = await _fileStorage.OpenReadAsync(state.Draft.SourceCvStoredPath, cancellationToken);
        if (stream is null)
        {
            return null;
        }

        var ext = Path.GetExtension(state.Draft.SourceCvFileName).ToLowerInvariant();
        var contentType = ext == ".pdf"
            ? "application/pdf"
            : "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

        return new SourceCvDownloadResult(stream, contentType, state.Draft.SourceCvFileName);
    }

    public async Task<WebsiteOperationResult> LoadSampleCvAsync(CancellationToken cancellationToken = default)
    {
        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var fullName = _userProfile.GetDisplayFullName();
        var slug = NormalizeSlug(string.Empty, fullName);

        state.Draft.FullName = fullName;
        state.Draft.ProfessionalTitle = "Yazılım ve Strateji Uzmanı";
        state.Draft.Biography = "Kurumsal yazılım mimarisi, veri odaklı karar destek sistemleri ve yapay zekâ destekli süreç otomasyonu alanlarında proje koordinasyonu ve geliştirme.";
        state.Draft.PublicSlug = slug;
        state.Draft.Education =
        [
            new EducationEntry
            {
                Institution = "Ankara Bilim Üniversitesi",
                Degree = "Bilgisayar Mühendisliği (Yüksek Lisans / Tasarım)",
                Period = "2024 – 2026"
            },
            new EducationEntry
            {
                Institution = "Orta Doğu Teknik Üniversitesi",
                Degree = "Bilgisayar Mühendisliği (Lisans)",
                Period = "2016 – 2020"
            }
        ];
        state.Draft.Experiences =
        [
            new ExperienceEntry
            {
                Role = "Kıdemli Yazılım ve Sistem Mimarı",
                Organization = "Kamu Dijital Dönüşüm Birimi",
                Period = "2023 – Günümüz",
                Summary = "Modüler .NET tabanlı kurumsal servislerin tasarımı, performans izleme ve açık veri entegrasyonları."
            },
            new ExperienceEntry
            {
                Role = "Yazılım Geliştirme Uzmanı",
                Organization = "Teknoloji Çözümleri A.Ş.",
                Period = "2020 – 2023",
                Summary = "Web uygulamaları, API güvenliği ve veri analitiği panellerinin geliştirilmesi."
            }
        ];
        state.Draft.Skills =
        [
            "C# / .NET 10",
            "ASP.NET Core MVC",
            "Yazılım Mimarisi",
            "Stratejik Planlama",
            "Veri Yönetişimi",
            "Yapay Zekâ Entegrasyonu"
        ];
        state.Draft.Contact = new ContactSettings
        {
            ShowEmail = true,
            PublicEmail = $"{slug.Replace("-", ".")}@ornek-kurum.org",
            ShowLinkedIn = true,
            LinkedInUrl = $"https://linkedin.com/in/{slug}",
            ShowCity = true,
            City = "Ankara, Türkiye",
            IncludePublicCvDownload = true
        };
        state.Draft.PrivatePhone = "+90 532 000 00 00";
        state.Draft.PrivateHomeAddress = "Çankaya / Ankara (Özel Ev Adresi)";
        state.Draft.SourceCvFileName = $"Ornek_CV_{slug}.docx";
        state.Draft.SourceCvUploadedAtUtc = DateTimeOffset.UtcNow;
        state.Draft.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await SaveRecordAsync(record, state, cancellationToken);
        return new WebsiteOperationResult(true, "Örnek CV alanları taslağa yüklendi (özel telefon ve ev adresi yayıma kapalı tutuluyor).");
    }

    public async Task<WebsiteOperationResult> ToggleShareableRecordAsync(Guid recordId, bool isShareable, CancellationToken cancellationToken = default)
    {
        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var item = state.ShareableRecords.FirstOrDefault(r => r.Id == recordId);
        if (item is null)
        {
            return new WebsiteOperationResult(false, "Kayıt bulunamadı.");
        }

        item.IsShareable = isShareable;
        await SaveRecordAsync(record, state, cancellationToken);

        return new WebsiteOperationResult(
            true,
            isShareable
                ? $"'{item.Title}' paylaşılabilir olarak işaretlendi ve yayın önerisi oluşturuldu."
                : $"'{item.Title}' paylaşılabilir listeden çıkarıldı.");
    }

    public async Task<WebsiteOperationResult> ApplyShareableRecordToDraftAsync(
        Guid recordId,
        string? customTitle,
        string? customSummary,
        CancellationToken cancellationToken = default)
    {
        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var item = state.ShareableRecords.FirstOrDefault(r => r.Id == recordId);

        // KT-02: Arşivden gelen paylaşılabilir kayıt doğrudan ID ile gelmişse arşivi kontrol et
        if (item is null)
        {
            var arch = await _db.ArchiveItems.AsNoTracking().FirstOrDefaultAsync(
                a => a.Id == recordId && a.OwnerUserId == _currentUser.UserId && !a.IsDeleted && a.IsShareable,
                cancellationToken);
            if (arch is not null)
            {
                item = new ShareableSourceRecord
                {
                    Id = arch.Id,
                    Title = arch.Title,
                    RecordType = arch.CollectionName,
                    DateLabel = arch.EventStartDate?.ToString("MMMM yyyy", new CultureInfo("tr-TR")) ?? "Güncel",
                    SuggestedHeadline = arch.Title,
                    SuggestedSummary = arch.ContentSummary ?? arch.Title,
                    SourceLink = $"/Knowledge?highlight={arch.Id}",
                    IsShareable = true
                };
            }
        }

        if (item is null)
        {
            return new WebsiteOperationResult(false, "Paylaşılabilir kayıt bulunamadı.");
        }

        var title = string.IsNullOrWhiteSpace(customTitle) ? item.SuggestedHeadline : customTitle.Trim();
        var summary = string.IsNullOrWhiteSpace(customSummary) ? item.SuggestedSummary : customSummary.Trim();

        var existing = state.Draft.SelectedWorks.FirstOrDefault(w =>
            string.Equals(w.SourceReference, item.Title, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Title = title;
            existing.Summary = summary;
            existing.DateLabel = item.DateLabel;
            existing.SourceUrl = item.SourceLink;
            existing.IsIncludedInPublic = true;
        }
        else
        {
            state.Draft.SelectedWorks.Insert(0, new SelectedWorkItem
            {
                Title = title,
                Summary = summary,
                Category = item.RecordType,
                DateLabel = item.DateLabel,
                SourceReference = item.Title,
                SourceUrl = item.SourceLink,
                IsIncludedInPublic = true
            });
        }

        item.IsAppliedToDraft = true;
        state.Draft.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await SaveRecordAsync(record, state, cancellationToken);
        return new WebsiteOperationResult(true, $"'{title}' seçili çalışmalar taslağına eklendi. Ziyaretçilere açmak için sürümü yayımlayın.");
    }

    public async Task<WebsiteOperationResult> AddShareableRecordAsync(CreateShareableRecordRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return new WebsiteOperationResult(false, "Kayıt başlığı boş olamaz.");
        }

        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var cleanTitle = request.Title.Trim();
        var cleanType = string.IsNullOrWhiteSpace(request.RecordType) ? "Proje" : request.RecordType.Trim();
        var cleanDate = string.IsNullOrWhiteSpace(request.DateLabel)
            ? _userProfile.FormatLocalDateTime(DateTimeOffset.UtcNow, "MMMM yyyy")
            : request.DateLabel.Trim();
        var cleanDesc = request.Description.Trim();

        state.ShareableRecords.Insert(0, new ShareableSourceRecord
        {
            Title = cleanTitle,
            RecordType = cleanType,
            DateLabel = cleanDate,
            RawDescription = cleanDesc,
            SuggestedHeadline = cleanTitle,
            SuggestedSummary = string.IsNullOrWhiteSpace(cleanDesc)
                ? $"{cleanDate} döneminde gerçekleştirilen {cleanType.ToLower(new CultureInfo("tr-TR"))} çalışması."
                : cleanDesc,
            SourceLink = string.IsNullOrWhiteSpace(request.SourceLink) ? "/Calendar" : request.SourceLink.Trim(),
            IsShareable = true,
            IsAppliedToDraft = false
        });

        await SaveRecordAsync(record, state, cancellationToken);
        return new WebsiteOperationResult(true, $"'{cleanTitle}' paylaşılabilir kayıt olarak eklendi ve yayın önerisi hazırlandı.");
    }

    public async Task<WebsiteOperationResult> AddSelectedWorkAsync(AddSelectedWorkRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return new WebsiteOperationResult(false, "Çalışma başlığı zorunludur.");
        }

        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        state.Draft.SelectedWorks.Insert(0, new SelectedWorkItem
        {
            Title = request.Title.Trim(),
            Summary = request.Summary.Trim(),
            Category = string.IsNullOrWhiteSpace(request.Category) ? "Seçili çalışma" : request.Category.Trim(),
            DateLabel = request.DateLabel.Trim(),
            SourceReference = string.IsNullOrWhiteSpace(request.SourceReference) ? null : request.SourceReference.Trim(),
            SourceUrl = string.IsNullOrWhiteSpace(request.SourceUrl) ? null : request.SourceUrl.Trim(),
            IsIncludedInPublic = true
        });
        state.Draft.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await SaveRecordAsync(record, state, cancellationToken);
        return new WebsiteOperationResult(true, $"'{request.Title.Trim()}' taslağa eklendi.");
    }

    public async Task<WebsiteOperationResult> EditSelectedWorkAsync(EditSelectedWorkRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return new WebsiteOperationResult(false, "Çalışma başlığı boş olamaz.");
        }

        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var work = state.Draft.SelectedWorks.FirstOrDefault(w => w.Id == request.WorkId);
        if (work is null)
        {
            return new WebsiteOperationResult(false, "Düzenlenecek çalışma bulunamadı.");
        }

        work.Title = request.Title.Trim();
        work.Summary = request.Summary.Trim();
        work.Category = string.IsNullOrWhiteSpace(request.Category) ? "Seçili çalışma" : request.Category.Trim();
        work.DateLabel = request.DateLabel.Trim();
        state.Draft.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await SaveRecordAsync(record, state, cancellationToken);
        return new WebsiteOperationResult(true, $"'{work.Title}' güncellendi.");
    }

    public async Task<WebsiteOperationResult> ToggleSelectedWorkAsync(Guid workId, bool isIncluded, CancellationToken cancellationToken = default)
    {
        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var work = state.Draft.SelectedWorks.FirstOrDefault(w => w.Id == workId);
        if (work is null)
        {
            return new WebsiteOperationResult(false, "Seçili çalışma bulunamadı.");
        }

        work.IsIncludedInPublic = isIncluded;
        state.Draft.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await SaveRecordAsync(record, state, cancellationToken);
        return new WebsiteOperationResult(true, isIncluded ? "Çalışma yayına dahil edildi." : "Çalışma yayından gizlendi.");
    }

    public async Task<WebsiteOperationResult> RemoveSelectedWorkAsync(Guid workId, CancellationToken cancellationToken = default)
    {
        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var removed = state.Draft.SelectedWorks.RemoveAll(w => w.Id == workId);
        if (removed == 0)
        {
            return new WebsiteOperationResult(false, "Çalışma bulunamadı.");
        }

        state.Draft.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await SaveRecordAsync(record, state, cancellationToken);
        return new WebsiteOperationResult(true, "Çalışma taslaktan kaldırıldı.");
    }

    public async Task<WebsiteOperationResult> PublishDraftAsync(string? changeNote, CancellationToken cancellationToken = default)
    {
        // NFR-BUT-01: Yayın işlemi veritabanı transaction'ı içinde atomik yürütülür
        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);

        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var draft = state.Draft;

        if (string.IsNullOrWhiteSpace(draft.FullName))
        {
            return new WebsiteOperationResult(false, "Yayımlamak için en azından 'Ad soyad' alanı dolu olmalıdır.");
        }

        var nextVersion = state.PublishedVersions.Count == 0
            ? 1
            : state.PublishedVersions.Max(v => v.VersionNumber) + 1;

        var now = DateTimeOffset.UtcNow;
        var snapshot = new PublishedSiteVersion
        {
            VersionNumber = nextVersion,
            PublishedAtUtc = now,
            ChangeNote = string.IsNullOrWhiteSpace(changeNote) ? $"Sürüm v{nextVersion} yayını" : changeNote.Trim(),
            FullName = draft.FullName,
            ProfessionalTitle = draft.ProfessionalTitle,
            Biography = draft.Biography,
            PublicSlug = NormalizeSlug(draft.PublicSlug, draft.FullName),
            Education = Clone(draft.Education),
            Experiences = Clone(draft.Experiences),
            Skills = [.. draft.Skills],
            SelectedWorks = Clone(draft.SelectedWorks.Where(w => w.IsIncludedInPublic).ToList()),
            Contact = Clone(draft.Contact),
            AiSharing = Clone(draft.AiSharing)
        };

        var currentActive = state.PublishedVersions.FirstOrDefault(v => v.VersionNumber == state.ActivePublishedVersionNumber);
        if (state.IsSitePublished && currentActive is not null && IsEquivalentContent(currentActive, snapshot))
        {
            await tx.CommitAsync(cancellationToken);
            return new WebsiteOperationResult(true, $"Sürüm v{currentActive.VersionNumber} zaten aynı içerikle yayında.");
        }

        state.PublishedVersions.Insert(0, snapshot);
        state.IsSitePublished = true;
        state.ActivePublishedVersionNumber = snapshot.VersionNumber;
        draft.IsPublished = true;
        draft.VersionNumber = snapshot.VersionNumber;
        draft.PublishedAtUtc = now;

        await SaveRecordAsync(record, state, cancellationToken);
        await tx.CommitAsync(cancellationToken);

        return new WebsiteOperationResult(true, $"Sürüm v{snapshot.VersionNumber} açık onayınızla yayımlandı! Ziyaretçi adresi: /p/{snapshot.PublicSlug}");
    }

    public async Task<WebsiteOperationResult> UnpublishSiteAsync(CancellationToken cancellationToken = default)
    {
        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        state.IsSitePublished = false;
        state.Draft.IsPublished = false;

        await SaveRecordAsync(record, state, cancellationToken);
        return new WebsiteOperationResult(true, "Web sitesi yayından kaldırıldı. Ziyaretçi görünümü ve yayıma özel CV bağlantısı kapatıldı.");
    }

    public async Task<WebsiteOperationResult> RepublishVersionAsync(int versionNumber, CancellationToken cancellationToken = default)
    {
        var (record, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var target = state.PublishedVersions.FirstOrDefault(v => v.VersionNumber == versionNumber);
        if (target is null)
        {
            return new WebsiteOperationResult(false, $"Sürüm v{versionNumber} bulunamadı.");
        }

        state.IsSitePublished = true;
        state.ActivePublishedVersionNumber = target.VersionNumber;
        state.Draft.IsPublished = true;
        state.Draft.VersionNumber = target.VersionNumber;
        state.Draft.PublishedAtUtc = DateTimeOffset.UtcNow;

        await SaveRecordAsync(record, state, cancellationToken);
        return new WebsiteOperationResult(true, $"Sürüm v{target.VersionNumber} yeniden aktif yayın olarak seçildi.");
    }

    public async Task<PublishedSiteVersion?> GetPublishedVersionAsync(int versionNumber, CancellationToken cancellationToken = default)
    {
        var (_, state) = await LoadOrSeedForCurrentUserAsync(cancellationToken);
        var version = state.PublishedVersions.FirstOrDefault(v => v.VersionNumber == versionNumber);
        return version is null ? null : Clone(version);
    }

    public async Task<PublishedSiteVersion?> GetLivePublishedSiteAsync(string? slug = null, CancellationToken cancellationToken = default)
    {
        var query = _db.WebsiteStudios.AsNoTracking().Where(x => x.IsSitePublished);
        if (!string.IsNullOrWhiteSpace(slug))
        {
            var normalized = slug.Trim().ToLowerInvariant();
            query = query.Where(x => x.PublicSlug.ToLower() == normalized);
        }

        var record = await query.FirstOrDefaultAsync(cancellationToken);
        if (record is null || record.ActivePublishedVersionNumber is null)
        {
            return null;
        }

        var state = DeserializeState(record.StateJson);
        if (state is null || !state.IsSitePublished || state.ActivePublishedVersionNumber is null)
        {
            return null;
        }

        var live = state.PublishedVersions.FirstOrDefault(v => v.VersionNumber == state.ActivePublishedVersionNumber.Value);
        return live is null ? null : Clone(live);
    }

    public async Task<PublicCvFileResult?> DownloadLivePublicCvAsync(string? slug = null, CancellationToken cancellationToken = default)
    {
        var live = await GetLivePublishedSiteAsync(slug, cancellationToken);
        if (live is null || !live.Contact.IncludePublicCvDownload)
        {
            return null;
        }

        return _publicCvGenerator.GeneratePublicCv(live);
    }

    public async Task<VisitorAiAnswerResult> AskVisitorAssistantAsync(string slug, string question, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return new VisitorAiAnswerResult(false, string.Empty, "Lütfen bir soru yazın.");
        }

        if (question.Length > 500)
        {
            return new VisitorAiAnswerResult(false, string.Empty, "Soru en fazla 500 karakter olabilir.");
        }

        var live = await GetLivePublishedSiteAsync(slug, cancellationToken);
        if (live is null)
        {
            return new VisitorAiAnswerResult(false, string.Empty, "Bu profil şu anda yayında değil.");
        }

        // NFR-GIZ-01: Yalnızca kullanıcının açıkça onayladığı yayımlanmış alanlar iletilir
        var allowedContext = BuildAllowedPublicContext(live);
        var systemInstruction =
            $"Sen {live.FullName} adlı profesyonelin herkese açık kişisel web sitesindeki yapay zekâ asistanısın. " +
            "Yalnızca verilen onaylı herkese açık profil bilgilerine dayanarak ziyaretçinin sorularını Türkçe, nazik, kısa ve net yanıtla; " +
            "uygun olduğunda iş birliği, iletişim veya seçili çalışmalar hakkında yapıcı öneriler sun. " +
            "Verilen bağlamda olmayan özel kişisel bilgileri uydurma.";

        var aiResponse = await _aiAssistant.AskAsync(
            new AiPromptRequest(
                UserPrompt: question.Trim(),
                SystemInstruction: systemInstruction,
                AllowedContextFields: allowedContext),
            cancellationToken);

        return aiResponse.IsSuccess
            ? new VisitorAiAnswerResult(true, aiResponse.Content, ModelUsed: aiResponse.ModelUsed)
            : new VisitorAiAnswerResult(false, string.Empty, aiResponse.ErrorMessage);
    }

    public async Task<VisitorAiAnswerResult> GetStudioImprovementSuggestionsAsync(CancellationToken cancellationToken = default)
    {
        var state = await GetStudioStateAsync(cancellationToken);
        var draft = state.Draft;
        var sharing = draft.AiSharing ?? new AiSharingSettings();

        var allowedContext = new Dictionary<string, string>
        {
            ["AdSoyad"] = draft.FullName,
            ["Unvan"] = draft.ProfessionalTitle
        };

        if (sharing.ShareBiography) allowedContext["Biyografi"] = draft.Biography;
        if (sharing.ShareSkills) allowedContext["Yetkinlikler"] = string.Join(", ", draft.Skills);
        if (sharing.ShareSelectedWorks) allowedContext["SeciliCalismaSayisi"] = draft.SelectedWorks.Count.ToString(CultureInfo.InvariantCulture);

        var aiResponse = await _aiAssistant.AskAsync(
            new AiPromptRequest(
                UserPrompt: "Profesyonel profilimi incele ve ziyaretçiler için daha etkileyici bir biyografi, öne çıkarılacak yetkinlikler ve 2-3 kısa geliştirme önerisi sun.",
                SystemInstruction: "Sen MyLife HUB Site Stüdyosu içerik danışmanısın. Yanıtını Türkçe, maddeler halinde ve kısa ver.",
                AllowedContextFields: allowedContext),
            cancellationToken);

        return aiResponse.IsSuccess
            ? new VisitorAiAnswerResult(true, aiResponse.Content, ModelUsed: aiResponse.ModelUsed)
            : new VisitorAiAnswerResult(false, string.Empty, aiResponse.ErrorMessage);
    }

    private static Dictionary<string, string> BuildAllowedPublicContext(PublishedSiteVersion live)
    {
        var sharing = live.AiSharing ?? new AiSharingSettings();
        var fields = new Dictionary<string, string>
        {
            ["AdSoyad"] = live.FullName,
            ["MeslekiUnvan"] = live.ProfessionalTitle
        };

        if (sharing.ShareBiography && !string.IsNullOrWhiteSpace(live.Biography))
        {
            fields["Biyografi"] = live.Biography;
        }

        if (sharing.ShareSkills && live.Skills.Count > 0)
        {
            fields["Yetkinlikler"] = string.Join(", ", live.Skills);
        }

        if (sharing.ShareExperiences && live.Experiences.Count > 0)
        {
            fields["Deneyimler"] = string.Join(" | ", live.Experiences.Select(e =>
                $"{e.Role} - {e.Organization} ({e.Period}): {e.Summary}"));
        }

        if (sharing.ShareEducation && live.Education.Count > 0)
        {
            fields["Egitim"] = string.Join(" | ", live.Education.Select(e =>
                $"{e.Institution} - {e.Degree} ({e.Period})"));
        }

        if (sharing.ShareSelectedWorks)
        {
            var publicWorks = live.SelectedWorks.Where(w => w.IsIncludedInPublic).ToList();
            if (publicWorks.Count > 0)
            {
                fields["SeciliCalismalar"] = string.Join(" | ", publicWorks.Select(w =>
                    $"{w.Title} ({w.Category}, {w.DateLabel}): {w.Summary}"));
            }
        }

        if (sharing.SharePublicContact)
        {
            if (live.Contact.ShowCity && !string.IsNullOrWhiteSpace(live.Contact.City))
            {
                fields["Sehir"] = live.Contact.City;
            }

            if (live.Contact.ShowEmail && !string.IsNullOrWhiteSpace(live.Contact.PublicEmail))
            {
                fields["GenelEposta"] = live.Contact.PublicEmail;
            }

            if (live.Contact.ShowLinkedIn && !string.IsNullOrWhiteSpace(live.Contact.LinkedInUrl))
            {
                fields["LinkedIn"] = live.Contact.LinkedInUrl;
            }
        }

        return fields;
    }

    private async Task<(WebsiteStudioRecord Record, WebsiteStudioState State)> LoadOrSeedForCurrentUserAsync(CancellationToken cancellationToken)
    {
        var ownerId = _currentUser.UserId;
        var record = await _db.WebsiteStudios.FirstOrDefaultAsync(x => x.OwnerUserId == ownerId, cancellationToken);

        if (record is not null)
        {
            var existingState = DeserializeState(record.StateJson);
            if (existingState is not null)
            {
                existingState.OwnerUserId = ownerId;
                return (record, existingState);
            }
        }

        var seeded = CreateInitialSeedState(ownerId);
        if (record is null)
        {
            record = new WebsiteStudioRecord
            {
                OwnerUserId = ownerId,
                PublicSlug = seeded.Draft.PublicSlug,
                IsSitePublished = seeded.IsSitePublished,
                ActivePublishedVersionNumber = seeded.ActivePublishedVersionNumber,
                StateJson = JsonSerializer.Serialize(seeded, JsonOptions),
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };
            _db.WebsiteStudios.Add(record);
        }
        else
        {
            record.PublicSlug = seeded.Draft.PublicSlug;
            record.StateJson = JsonSerializer.Serialize(seeded, JsonOptions);
            record.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return (record, seeded);
    }

    private async Task SaveRecordAsync(WebsiteStudioRecord record, WebsiteStudioState state, CancellationToken cancellationToken)
    {
        record.PublicSlug = state.IsSitePublished && state.ActivePublishedVersionNumber is int activeVer
            ? state.PublishedVersions.FirstOrDefault(v => v.VersionNumber == activeVer)?.PublicSlug ?? state.Draft.PublicSlug
            : state.Draft.PublicSlug;
        record.IsSitePublished = state.IsSitePublished;
        record.ActivePublishedVersionNumber = state.ActivePublishedVersionNumber;
        record.StateJson = JsonSerializer.Serialize(state, JsonOptions);
        record.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
    }

    private WebsiteStudioState CreateInitialSeedState(string ownerUserId)
    {
        var fullName = _userProfile.GetDisplayFullName();
        var slug = NormalizeSlug(string.Empty, fullName);

        return new WebsiteStudioState
        {
            OwnerUserId = ownerUserId,
            IsSitePublished = false,
            ActivePublishedVersionNumber = null,
            Draft = new ProfileDraft
            {
                OwnerUserId = ownerUserId,
                FullName = fullName,
                ProfessionalTitle = "Strateji ve Planlama Uzmanı",
                Biography = "Kamu hizmetlerinde stratejik planlama, performans izleme, kurumsal yazılım mimarisi ve proje koordinasyonu.",
                PublicSlug = slug,
                IsPublished = false,
                VersionNumber = 1,
                Education =
                [
                    new EducationEntry
                    {
                        Institution = "Ankara Bilim Üniversitesi",
                        Degree = "Mühendislik Tasarımı & Yazılım Mimarisi",
                        Period = "2024 – 2026"
                    }
                ],
                Experiences =
                [
                    new ExperienceEntry
                    {
                        Role = "Strateji ve Planlama Uzmanı",
                        Organization = "Kurumsal Dönüşüm Direktörlüğü",
                        Period = "2022 – Günümüz",
                        Summary = "Stratejik planlama, performans göstergeleri ve dijital süreç koordinasyonu."
                    }
                ],
                Skills = ["Stratejik Planlama", "Proje Koordinasyonu", "Veri Yönetişimi", "ASP.NET Core / .NET 10"],
                SelectedWorks =
                [
                    new SelectedWorkItem
                    {
                        Title = "Kamu Verisi Çalıştayı",
                        Summary = "Açık kamu verisi standartları ve karar destek panelleri üzerine konuşma ve çalıştay koordinasyonu.",
                        Category = "Seçili çalışma",
                        DateLabel = "Kasım 2026",
                        SourceReference = "Kamu Verisi Çalıştayı",
                        SourceUrl = "/Calendar",
                        IsIncludedInPublic = true
                    }
                ],
                Contact = new ContactSettings
                {
                    ShowEmail = true,
                    PublicEmail = $"{slug.Replace("-", ".")}@ornek-kurum.org",
                    ShowLinkedIn = true,
                    LinkedInUrl = $"https://linkedin.com/in/{slug}",
                    ShowCity = true,
                    City = "Ankara, Türkiye",
                    IncludePublicCvDownload = true
                },
                AiSharing = new AiSharingSettings(),
                PrivatePhone = "+90 532 000 00 00",
                PrivateHomeAddress = "Çankaya / Ankara (Özel Ev Adresi)"
            },
            ShareableRecords =
            [
                new ShareableSourceRecord
                {
                    Title = "Kamu Verisi Çalıştayı",
                    RecordType = "Konuşma / Çalıştay",
                    DateLabel = "Kasım 2026",
                    RawDescription = "Kamu kurumlarında açık veri paylaşımı, gizlilik filtreleri ve performans izleme paneli sunumu.",
                    SuggestedHeadline = "Kamu Verisi Çalıştayı — Açık Veri ve Performans İzleme Sunumu",
                    SuggestedSummary = "Kasım 2026'da gerçekleştirilen Kamu Verisi Çalıştayı kapsamında stratejik performans izleme ve gizlilik odaklı veri paylaşımı yaklaşımı sunuldu.",
                    SourceLink = "/Calendar",
                    IsShareable = true,
                    IsAppliedToDraft = false
                },
                new ShareableSourceRecord
                {
                    Title = "Yapay Zekâ Destekli Süreç Otomasyonu Sertifikası",
                    RecordType = "Sertifika",
                    DateLabel = "Ekim 2026",
                    RawDescription = "Kurumsal uygulamalarda güvenli LLM entegrasyonu ve gizlilik tasarımı programı.",
                    SuggestedHeadline = "Kurumsal Yapay Zekâ ve Gizlilik Tasarımı Sertifikası",
                    SuggestedSummary = "Ekim 2026'da tamamlanan program kapsamında veri maskeleme ve güvenli yapay zekâ entegrasyon mimarileri sertifikalandırıldı.",
                    SourceLink = "/Knowledge",
                    IsShareable = true,
                    IsAppliedToDraft = false
                }
            ]
        };
    }

    private static WebsiteStudioState? DeserializeState(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<WebsiteStudioState>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsEquivalentContent(PublishedSiteVersion a, PublishedSiteVersion b)
    {
        return string.Equals(a.FullName, b.FullName, StringComparison.Ordinal)
            && string.Equals(a.ProfessionalTitle, b.ProfessionalTitle, StringComparison.Ordinal)
            && string.Equals(a.Biography, b.Biography, StringComparison.Ordinal)
            && string.Equals(a.PublicSlug, b.PublicSlug, StringComparison.Ordinal)
            && JsonSerializer.Serialize(a.Education) == JsonSerializer.Serialize(b.Education)
            && JsonSerializer.Serialize(a.Experiences) == JsonSerializer.Serialize(b.Experiences)
            && JsonSerializer.Serialize(a.Skills) == JsonSerializer.Serialize(b.Skills)
            && JsonSerializer.Serialize(a.SelectedWorks) == JsonSerializer.Serialize(b.SelectedWorks)
            && JsonSerializer.Serialize(a.Contact) == JsonSerializer.Serialize(b.Contact)
            && JsonSerializer.Serialize(a.AiSharing) == JsonSerializer.Serialize(b.AiSharing);
    }

    private static List<EducationEntry> ParseEducationText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var result = new List<EducationEntry>();
        foreach (var rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            result.Add(new EducationEntry
            {
                Institution = parts.ElementAtOrDefault(0) ?? string.Empty,
                Degree = parts.ElementAtOrDefault(1) ?? string.Empty,
                Period = parts.ElementAtOrDefault(2) ?? string.Empty
            });
        }
        return result;
    }

    private static List<ExperienceEntry> ParseExperiencesText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var result = new List<ExperienceEntry>();
        foreach (var rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            result.Add(new ExperienceEntry
            {
                Role = parts.ElementAtOrDefault(0) ?? string.Empty,
                Organization = parts.ElementAtOrDefault(1) ?? string.Empty,
                Period = parts.ElementAtOrDefault(2) ?? string.Empty,
                Summary = parts.ElementAtOrDefault(3) ?? string.Empty
            });
        }
        return result;
    }

    private static List<string> ParseSkillsText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        return text
            .Split([',', '\r', '\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string NormalizeSlug(string? input, string fallbackName)
    {
        var source = string.IsNullOrWhiteSpace(input) ? fallbackName : input;
        if (string.IsNullOrWhiteSpace(source)) return "profil";

        var lower = source.Trim().ToLower(new CultureInfo("tr-TR"))
            .Replace('ç', 'c').Replace('ğ', 'g').Replace('ı', 'i')
            .Replace('ö', 'o').Replace('ş', 's').Replace('ü', 'u');

        var cleaned = SlugInvalidCharsRegex().Replace(lower, "-").Trim('-');
        cleaned = MultiDashRegex().Replace(cleaned, "-");
        return string.IsNullOrWhiteSpace(cleaned) ? "profil" : cleaned;
    }

    private static T Clone<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, JsonOptions), JsonOptions)!;

    [GeneratedRegex(@"[^a-z0-9\-]")]
    private static partial Regex SlugInvalidCharsRegex();

    [GeneratedRegex(@"-{2,}")]
    private static partial Regex MultiDashRegex();
}
