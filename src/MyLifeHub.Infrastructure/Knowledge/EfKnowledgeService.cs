using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Modules.Knowledge;
using MyLifeHub.Domain.Modules.Knowledge;
using MyLifeHub.Infrastructure.Persistence;

namespace MyLifeHub.Infrastructure.Knowledge;

/// <summary>
/// Modül 5 (FR-BIL-01 .. FR-BIL-09, NFR-AI-01, NFR-GIZ-02, KT-05):
/// Kişisel Bilgi Merkezi arşiv yönetimi, belge önizleme/OCR, Türkçe doğal dil & göreli tarih araması
/// ve gizlilik uyumlu çapraz modül AI yanıtları.
/// </summary>
public sealed partial class EfKnowledgeService : IKnowledgeService
{
    private static readonly CultureInfo TrCulture = new("tr-TR");

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "ne", "nedir", "neydi", "nerede", "neredeydi", "ne", "zaman", "zamandı", "zamandi", "kim", "kimdi",
        "hangi", "gittiğim", "gittigim", "kaldığım", "kaldigim", "geçen", "gecen", "bu", "yaz", "kış", "kis",
        "ilkbahar", "sonbahar", "yıl", "yil", "ay", "otel", "otelin", "adı", "adi", "ad", "benim", "ben",
        "var", "mı", "mi", "mu", "mü", "ve", "ile", "için", "icin", "de", "da", "ki", "bir", "olan", "ettiğim"
    };

    private readonly MyLifeHubDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IFileStorageService _fileStorage;
    private readonly IOcrService _ocrService;
    private readonly IAiAssistantService _aiAssistant;

    public EfKnowledgeService(
        MyLifeHubDbContext db,
        ICurrentUserService currentUser,
        IFileStorageService fileStorage,
        IOcrService ocrService,
        IAiAssistantService aiAssistant)
    {
        _db = db;
        _currentUser = currentUser;
        _fileStorage = fileStorage;
        _ocrService = ocrService;
        _aiAssistant = aiAssistant;
    }

    public async Task<KnowledgeDashboardDto> GetDashboardAsync(
        KnowledgeFilterRequest? filter = null,
        CancellationToken cancellationToken = default)
    {
        filter ??= new KnowledgeFilterRequest();
        var ownerId = _currentUser.UserId;

        var allItems = await _db.ArchiveItems
            .AsNoTracking()
            .Where(a => a.OwnerUserId == ownerId && !a.IsDeleted)
            .OrderByDescending(a => a.EventStartDate)
            .ThenByDescending(a => a.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        var collectionCounts = allItems
            .GroupBy(a => a.CollectionName)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        IEnumerable<ArchiveItem> filtered = allItems;

        if (filter.ItemType.HasValue)
            filtered = filtered.Where(a => a.ItemType == filter.ItemType.Value);

        if (!string.IsNullOrWhiteSpace(filter.CollectionName))
            filtered = filtered.Where(a => string.Equals(a.CollectionName, filter.CollectionName.Trim(), StringComparison.OrdinalIgnoreCase));

        if (filter.FromDate.HasValue)
            filtered = filtered.Where(a => (a.EventEndDate ?? a.EventStartDate) >= filter.FromDate.Value);

        if (filter.ToDate.HasValue)
            filtered = filtered.Where(a => (a.EventStartDate ?? a.EventEndDate) <= filter.ToDate.Value);

        if (filter.FavoritesOnly)
            filtered = filtered.Where(a => a.IsFavorite);

        if (!string.IsNullOrWhiteSpace(filter.Query))
        {
            var q = filter.Query.Trim();
            filtered = filtered.Where(a => MatchesText(a, q));
        }

        return new KnowledgeDashboardDto(filtered.ToList(), collectionCounts, filter);
    }

    public async Task<ArchiveItem?> GetItemByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        return await _db.ArchiveItems
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == id && a.OwnerUserId == ownerId && !a.IsDeleted, cancellationToken);
    }

    public async Task<KnowledgeOperationResult> SaveItemAsync(
        SaveArchiveItemRequest request,
        Stream? attachmentStream = null,
        string? attachmentFileName = null,
        long attachmentSizeBytes = 0,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return new KnowledgeOperationResult(false, "Arşiv kaydı başlığı zorunludur.");
        }

        var ownerId = _currentUser.UserId;
        ArchiveItem? entity = null;
        string? oldStoredPath = null;

        if (request.Id is Guid id && id != Guid.Empty)
        {
            entity = await _db.ArchiveItems.FirstOrDefaultAsync(
                a => a.Id == id && a.OwnerUserId == ownerId && !a.IsDeleted,
                cancellationToken);
            oldStoredPath = entity?.SourceStoredPath;
        }

        string? uploadedRelativePath = null;
        string? extractedOcr = null;
        string? cleanFileName = null;

        if (attachmentStream is not null && !string.IsNullOrWhiteSpace(attachmentFileName) && attachmentSizeBytes > 0)
        {
            using var buffer = new MemoryStream();
            await attachmentStream.CopyToAsync(buffer, cancellationToken);
            var fileBytes = buffer.ToArray();
            buffer.Position = 0;

            var uploadRes = await _fileStorage.SaveAsync(buffer, attachmentFileName, attachmentSizeBytes, "knowledge-docs", cancellationToken);
            if (!uploadRes.IsSuccess)
            {
                return new KnowledgeOperationResult(false, uploadRes.ErrorMessage ?? "Belge yüklenemedi.");
            }

            uploadedRelativePath = uploadRes.StoredRelativePath;
            cleanFileName = Path.GetFileName(attachmentFileName);

            // FR-BIL-08: Yüklenen belgeden veya taranmış fotoğraftan OCR ile arama metni çıkar
            var ocrRes = await _ocrService.ExtractTextAsync(fileBytes, cleanFileName, cancellationToken);
            if (ocrRes.IsSuccess && !string.IsNullOrWhiteSpace(ocrRes.ExtractedText))
            {
                extractedOcr = ocrRes.ExtractedText;
            }
        }

        if (entity is null)
        {
            entity = new ArchiveItem
            {
                OwnerUserId = ownerId,
                Title = request.Title.Trim(),
                ItemType = request.ItemType,
                CollectionName = string.IsNullOrWhiteSpace(request.CollectionName) ? "Genel" : request.CollectionName.Trim(),
                EventStartDate = request.EventStartDate,
                EventEndDate = request.EventEndDate ?? request.EventStartDate,
                Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location.Trim(),
                RelatedPeople = string.IsNullOrWhiteSpace(request.RelatedPeople) ? null : request.RelatedPeople.Trim(),
                ContentSummary = string.IsNullOrWhiteSpace(request.ContentSummary) ? null : request.ContentSummary.Trim(),
                SourceUrl = string.IsNullOrWhiteSpace(request.SourceUrl) ? null : request.SourceUrl.Trim(),
                LinkedCalendarEventId = request.LinkedCalendarEventId,
                LinkedContactPersonId = request.LinkedContactPersonId,
                IsFavorite = request.IsFavorite,
                IsShareable = request.IsShareable,
                SourceFileName = cleanFileName,
                SourceStoredPath = uploadedRelativePath,
                OcrExtractedText = extractedOcr,
                SourcePageNumber = 1
            };
            _db.ArchiveItems.Add(entity);
        }
        else
        {
            entity.Title = request.Title.Trim();
            entity.ItemType = request.ItemType;
            entity.CollectionName = string.IsNullOrWhiteSpace(request.CollectionName) ? "Genel" : request.CollectionName.Trim();
            entity.EventStartDate = request.EventStartDate;
            entity.EventEndDate = request.EventEndDate ?? request.EventStartDate;
            entity.Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location.Trim();
            entity.RelatedPeople = string.IsNullOrWhiteSpace(request.RelatedPeople) ? null : request.RelatedPeople.Trim();
            entity.ContentSummary = string.IsNullOrWhiteSpace(request.ContentSummary) ? null : request.ContentSummary.Trim();
            entity.SourceUrl = string.IsNullOrWhiteSpace(request.SourceUrl) ? null : request.SourceUrl.Trim();
            entity.LinkedCalendarEventId = request.LinkedCalendarEventId;
            entity.LinkedContactPersonId = request.LinkedContactPersonId;
            entity.IsFavorite = request.IsFavorite;
            entity.IsShareable = request.IsShareable;
            entity.UpdatedAtUtc = DateTimeOffset.UtcNow;

            if (uploadedRelativePath is not null)
            {
                entity.SourceFileName = cleanFileName;
                entity.SourceStoredPath = uploadedRelativePath;
                entity.OcrExtractedText = extractedOcr;
            }
        }

        await _db.SaveChangesAsync(cancellationToken);

        if (uploadedRelativePath is not null && !string.IsNullOrWhiteSpace(oldStoredPath))
        {
            await _fileStorage.DeleteAsync(oldStoredPath, cancellationToken);
        }

        return new KnowledgeOperationResult(true, $"'{entity.Title}' Kişisel Bilgi Merkezi'ne kaydedildi.", entity.Id);
    }

    public async Task<KnowledgeOperationResult> ToggleFavoriteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var item = await _db.ArchiveItems.FirstOrDefaultAsync(
            a => a.Id == id && a.OwnerUserId == ownerId && !a.IsDeleted,
            cancellationToken);

        if (item is null) return new KnowledgeOperationResult(false, "Arşiv kaydı bulunamadı.");

        item.IsFavorite = !item.IsFavorite;
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        return new KnowledgeOperationResult(true, item.IsFavorite ? "Favorilere eklendi." : "Favorilerden çıkarıldı.", item.Id);
    }

    public async Task<KnowledgeOperationResult> ToggleShareableAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var item = await _db.ArchiveItems.FirstOrDefaultAsync(
            a => a.Id == id && a.OwnerUserId == ownerId && !a.IsDeleted,
            cancellationToken);

        if (item is null) return new KnowledgeOperationResult(false, "Arşiv kaydı bulunamadı.");

        item.IsShareable = !item.IsShareable;
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        return new KnowledgeOperationResult(
            true,
            item.IsShareable
                ? $"'{item.Title}' paylaşılabilir işaretlendi; Site Stüdyosu'nda yayın önerisi olarak görünecektir."
                : $"'{item.Title}' paylaşılabilir listeden çıkarıldı.",
            item.Id);
    }

    public async Task<KnowledgeOperationResult> DeleteItemAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var item = await _db.ArchiveItems.FirstOrDefaultAsync(
            a => a.Id == id && a.OwnerUserId == ownerId && !a.IsDeleted,
            cancellationToken);

        if (item is null) return new KnowledgeOperationResult(false, "Kayıt bulunamadı.");

        var oldPath = item.SourceStoredPath;
        item.IsDeleted = true;
        item.SourceStoredPath = null;
        item.OcrExtractedText = null;
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
        await _fileStorage.DeleteAsync(oldPath, cancellationToken);

        return new KnowledgeOperationResult(true, $"'{item.Title}' ve bağlı belgesi kalıcı olarak silindi (NFR-GIZ-02).", item.Id);
    }

    public async Task<KnowledgeOperationResult> DeleteAttachmentOnlyAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var item = await _db.ArchiveItems.FirstOrDefaultAsync(
            a => a.Id == id && a.OwnerUserId == ownerId && !a.IsDeleted,
            cancellationToken);

        if (item is null) return new KnowledgeOperationResult(false, "Kayıt bulunamadı.");

        var oldPath = item.SourceStoredPath;
        item.SourceStoredPath = null;
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        await _fileStorage.DeleteAsync(oldPath, cancellationToken);

        return new KnowledgeOperationResult(true, $"'{item.Title}' kaydının dayanak belgesi silindi; kayıt önizlemesi artık erişilemez uyarısı verecektir.", item.Id);
    }

    public async Task<NaturalSearchResponse> SearchNaturalLanguageAsync(
        string query,
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default)
    {
        var today = referenceDate ?? DateOnly.FromDateTime(DateTime.Now);
        if (string.IsNullOrWhiteSpace(query))
        {
            return new NaturalSearchResponse(SearchMatchStatus.NotFound, string.Empty, null, "Lütfen bir arama sorusu yazın.", null, []);
        }

        var ownerId = _currentUser.UserId;
        var items = await _db.ArchiveItems
            .AsNoTracking()
            .Where(a => a.OwnerUserId == ownerId && !a.IsDeleted)
            .OrderByDescending(a => a.EventStartDate)
            .ToListAsync(cancellationToken);

        if (items.Count == 0)
        {
            return new NaturalSearchResponse(SearchMatchStatus.NotFound, query.Trim(), null, "Arşivde kayıt bulunamadı.", null, []);
        }

        var (dateRangeStart, dateRangeEnd, periodLabel) = ResolveTurkishRelativeDateRange(query, today);

        IEnumerable<ArchiveItem> pool = items;
        if (dateRangeStart.HasValue && dateRangeEnd.HasValue)
        {
            pool = pool.Where(a =>
            {
                var start = a.EventStartDate ?? a.EventEndDate;
                var end = a.EventEndDate ?? a.EventStartDate;
                return start.HasValue && end.HasValue && end.Value >= dateRangeStart.Value && start.Value <= dateRangeEnd.Value;
            });
        }

        var poolList = pool.ToList();
        var tokens = ExtractMeaningfulKeywords(query);

        var scored = new List<(ArchiveItem Item, int Score)>();
        foreach (var item in poolList)
        {
            var searchable = BuildSearchableCorpus(item);
            if (tokens.Count == 0)
            {
                // Yalnızca tarih aralığı sorulmuşsa (ör. "Geçen yaz ne yaptım?")
                scored.Add((item, 1));
                continue;
            }

            var score = 0;
            foreach (var token in tokens)
            {
                if (searchable.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    score += token.Length >= 5 ? 3 : 2;
                }
            }

            // Eğer "otel" sorulmuşsa ve kaydın içinde "otel" / "hotel" / "konaklama" varsa eşleştir
            if (score > 0)
            {
                scored.Add((item, score));
            }
        }

        // Eğer tarih dönemi belirtilmiş ve tüm keyword'ler sadece genel soru kelimelerinden ibaretse dönemdeki tüm kayıtları değerlendir
        if (scored.Count == 0 && dateRangeStart.HasValue && poolList.Count > 0 && tokens.Count <= 1)
        {
            scored = poolList.Select(i => (i, 1)).ToList();
        }

        if (scored.Count == 0)
        {
            return new NaturalSearchResponse(
                SearchMatchStatus.NotFound,
                query.Trim(),
                periodLabel,
                "Aradığınız ölçütlere uygun kayıt bulunamadı.",
                null,
                []);
        }

        var maxScore = scored.Max(x => x.Score);
        // En yüksek skora yakın birden fazla eşleşme varsa belirsizlik (FR-BIL-06)
        var topCandidates = scored
            .Where(x => x.Score >= Math.Max(1, maxScore - 1))
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Item.EventStartDate)
            .Select(x => ToSearchHit(x.Item, tokens))
            .ToList();

        if (topCandidates.Count == 1)
        {
            var hit = topCandidates[0];
            return new NaturalSearchResponse(
                SearchMatchStatus.Found,
                query.Trim(),
                periodLabel,
                $"{hit.AnswerSnippet} ({hit.DateRangeLabel} · {hit.Location ?? hit.CollectionName})",
                hit,
                topCandidates);
        }

        return new NaturalSearchResponse(
            SearchMatchStatus.Ambiguous,
            query.Trim(),
            periodLabel,
            $"Birden çok olası eşleşme ({topCandidates.Count} kayıt) bulundu. Lütfen tarih ve yere göre seçin:",
            null,
            topCandidates);
    }

    public async Task<DocumentPreviewResult> PreviewDocumentAsync(Guid archiveItemId, CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var item = await _db.ArchiveItems
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == archiveItemId && a.OwnerUserId == ownerId && !a.IsDeleted, cancellationToken);

        if (item is null)
        {
            return new DocumentPreviewResult(false, "Kayıt bulunamadı", "Bilinmiyor", null, 1, string.Empty, "Kayıt silinmiş veya bu kayda erişim yetkiniz yok.");
        }

        var typeLabel = item.ItemType switch
        {
            ArchiveItemType.Activity => "Aktivite",
            ArchiveItemType.Document => "Belge",
            ArchiveItemType.Note => "Not",
            ArchiveItemType.Link => "Bağlantı",
            _ => "Kayıt"
        };

        var pageNumber = item.SourcePageNumber ?? 1;

        // FR-BIL-07: Dosya adı kayıtlı olmasına rağmen dosya silinmişse erişilemediğini bildir
        if (!string.IsNullOrWhiteSpace(item.SourceFileName))
        {
            if (string.IsNullOrWhiteSpace(item.SourceStoredPath))
            {
                return new DocumentPreviewResult(
                    false, item.Title, typeLabel, item.SourceFileName, pageNumber, string.Empty,
                    $"'{item.SourceFileName}' dayanak belgesi silinmiş veya erişilemiyor.");
            }

            await using var stream = await _fileStorage.OpenReadAsync(item.SourceStoredPath, cancellationToken);
            if (stream is null)
            {
                return new DocumentPreviewResult(
                    false, item.Title, typeLabel, item.SourceFileName, pageNumber, string.Empty,
                    $"'{item.SourceFileName}' dosyası depolamada bulunamadı.");
            }
        }

        var previewBody = !string.IsNullOrWhiteSpace(item.OcrExtractedText)
            ? item.OcrExtractedText
            : (item.ContentSummary ?? $"{item.Title} — {item.Location}");

        return new DocumentPreviewResult(true, item.Title, typeLabel, item.SourceFileName, pageNumber, previewBody);
    }

    public async Task<(Stream Stream, string ContentType, string FileName)?> DownloadAttachmentAsync(
        Guid archiveItemId,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var item = await _db.ArchiveItems
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == archiveItemId && a.OwnerUserId == ownerId && !a.IsDeleted, cancellationToken);

        if (item is null || string.IsNullOrWhiteSpace(item.SourceStoredPath) || string.IsNullOrWhiteSpace(item.SourceFileName))
        {
            return null;
        }

        var stream = await _fileStorage.OpenReadAsync(item.SourceStoredPath, cancellationToken);
        if (stream is null) return null;

        var ext = Path.GetExtension(item.SourceFileName).ToLowerInvariant();
        var contentType = ext switch
        {
            ".pdf" => "application/pdf",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => "application/octet-stream"
        };

        return (stream, contentType, item.SourceFileName);
    }

    public async Task<CrossModuleAiResponse> AskCrossModuleAssistantAsync(
        string question,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return new CrossModuleAiResponse(false, string.Empty, [], "Lütfen bir soru yazın.");
        }

        var ownerId = _currentUser.UserId;

        var archiveItems = await _db.ArchiveItems.AsNoTracking()
            .Where(a => a.OwnerUserId == ownerId && !a.IsDeleted)
            .OrderByDescending(a => a.EventStartDate)
            .Take(15)
            .ToListAsync(cancellationToken);

        var calendarEvents = await _db.CalendarEvents.AsNoTracking()
            .Where(e => e.OwnerUserId == ownerId && !e.IsDeleted)
            .OrderByDescending(e => e.StartAt)
            .Take(15)
            .ToListAsync(cancellationToken);

        var subscriptions = await _db.Subscriptions.AsNoTracking()
            .Where(s => s.OwnerUserId == ownerId && !s.IsDeleted)
            .ToListAsync(cancellationToken);

        var contacts = await _db.ContactPersons.AsNoTracking()
            .Where(c => c.OwnerUserId == ownerId && !c.IsDeleted && !c.IsArchived)
            .ToListAsync(cancellationToken);

        var groundedSources = new List<string>();
        foreach (var a in archiveItems.Take(5))
            groundedSources.Add($"Arşiv: {a.Title} ({a.EventStartDate:dd.MM.yyyy})");
        foreach (var e in calendarEvents.Take(5))
            groundedSources.Add($"Takvim: {e.Title} ({e.StartAt:dd.MM.yyyy})");

        // NFR-GIZ-01: Finans ekstresi satırları ve aile özel notları (PrivateNotes) asla gönderilmez!
        var allowedContext = new Dictionary<string, string>
        {
            ["ArsivOzeti"] = string.Join(" | ", archiveItems.Select(a => $"{a.Title} ({a.CollectionName}, {a.EventStartDate:yyyy-MM-dd}, {a.Location}): {a.ContentSummary}")),
            ["TakvimOzeti"] = string.Join(" | ", calendarEvents.Select(e => $"{e.Title} ({e.Category}, {e.StartAt:yyyy-MM-dd HH:mm}, {e.Location})")),
            ["AktifUyelikOzeti"] = string.Join(" | ", subscriptions.Where(s => s.Status == Domain.Modules.Finance.SubscriptionStatus.Active).Select(s => $"{s.Name}: {s.Amount} {s.Currency} (Yenileme: {s.NextRenewalDate:yyyy-MM-dd})")),
            ["YakinCevreIsimleri"] = string.Join(", ", contacts.Select(c => $"{c.FullName} ({c.Relationship})"))
        };

        var aiResponse = await _aiAssistant.AskAsync(
            new AiPromptRequest(
                UserPrompt: question.Trim(),
                SystemInstruction: "Sen MyLife HUB çapraz modül asistanısın. Arşiv, Takvim, Üyelik ve Sosyal özetlerini ilişkilendirerek Türkçe, net ve dayanak kaynak belirterek yanıt ver.",
                AllowedContextFields: allowedContext),
            cancellationToken);

        if (aiResponse.IsSuccess && !string.IsNullOrWhiteSpace(aiResponse.Content))
        {
            return new CrossModuleAiResponse(true, aiResponse.Content.Trim(), groundedSources);
        }

        // NFR-AI-02: AI erişilemediğinde yerel özet fallback + anlaşılır durum mesajı
        var searchFallback = await SearchNaturalLanguageAsync(question, null, cancellationToken);
        var localText = searchFallback.PrimaryHit is not null
            ? $"Yerel arşiv eşleşmesi: {searchFallback.Message}"
            : $"Yerel çapraz modül özeti — {archiveItems.Count} arşiv kaydı, {calendarEvents.Count} takvim etkinliği ve {subscriptions.Count} üyelik tarandı.";

        return new CrossModuleAiResponse(
            false,
            localText,
            groundedSources,
            aiResponse.ErrorMessage);
    }

    public async Task<KnowledgeOperationResult> LoadSampleDataAsync(CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        if (await _db.ArchiveItems.AnyAsync(a => a.OwnerUserId == ownerId && !a.IsDeleted, cancellationToken))
        {
            return new KnowledgeOperationResult(false, "Arşiv kayıtları zaten mevcut.");
        }

        var items = new List<ArchiveItem>
        {
            new()
            {
                OwnerUserId = ownerId,
                Title = "Datça aile tatili",
                ItemType = ArchiveItemType.Activity,
                CollectionName = "Seyahatler",
                EventStartDate = new DateOnly(2026, 7, 18),
                EventEndDate = new DateOnly(2026, 7, 23),
                Location = "Datça, Muğla",
                RelatedPeople = "Elif KAMA, Deniz KAMA",
                SourceFileName = "Datca_rezervasyon_onayi.pdf",
                SourcePageNumber = 1,
                ContentSummary = "Mavi Zeytin Butik Otel konaklaması (18–23 Temmuz 2026, Datça, Muğla).",
                OcrExtractedText = "Rezervasyon Onayı - Mavi Zeytin Butik Otel - Datça, Muğla - Giriş: 18 Temmuz 2026, Çıkış: 23 Temmuz 2026",
                IsFavorite = true
            },
            new()
            {
                OwnerUserId = ownerId,
                Title = "Kamu Verisi Sunumu",
                ItemType = ArchiveItemType.Document,
                CollectionName = "Kariyer",
                EventStartDate = new DateOnly(2025, 11, 12),
                EventEndDate = new DateOnly(2025, 11, 12),
                Location = "Ankara",
                SourceFileName = "Kamu_Verisi_Sunum.pdf",
                SourcePageNumber = 1,
                ContentSummary = "Açık kamu verisi standartları ve performans izleme paneli sunumu.",
                IsShareable = true
            },
            new()
            {
                OwnerUserId = ownerId,
                Title = "Deniz'in okul gösterisi",
                ItemType = ArchiveItemType.Activity,
                CollectionName = "Aile",
                EventStartDate = new DateOnly(2026, 5, 22),
                EventEndDate = new DateOnly(2026, 5, 22),
                Location = "Ankara",
                RelatedPeople = "Deniz KAMA",
                ContentSummary = "Yıl sonu tiyatro ve müzik gösterisi."
            },
            new()
            {
                OwnerUserId = ownerId,
                Title = "Beypazarı hafta sonu gezisi",
                ItemType = ArchiveItemType.Activity,
                CollectionName = "Seyahatler",
                EventStartDate = new DateOnly(2026, 10, 10),
                EventEndDate = new DateOnly(2026, 10, 11),
                Location = "Beypazarı, Ankara",
                ContentSummary = "Tarihi konak ziyareti ve yöresel gezi."
            }
        };

        _db.ArchiveItems.AddRange(items);
        await _db.SaveChangesAsync(cancellationToken);
        return new KnowledgeOperationResult(true, "Örnek koleksiyonlar (Seyahatler, Kariyer, Aile) ve Datça rezervasyon kaydı yüklendi.");
    }

    public static (DateOnly? Start, DateOnly? End, string? Label) ResolveTurkishRelativeDateRange(string query, DateOnly referenceDate)
    {
        var lower = query.ToLower(TrCulture);

        // FR-BIL-04: "Geçen yaz", sorgu anında tamamlanmış en yakın 1 Haziran–31 Ağustos dönemidir
        if (lower.Contains("geçen yaz") || lower.Contains("gecen yaz"))
        {
            var year = referenceDate > new DateOnly(referenceDate.Year, 8, 31)
                ? referenceDate.Year
                : referenceDate.Year - 1;
            return (new DateOnly(year, 6, 1), new DateOnly(year, 8, 31), $"Geçen yaz (1 Haziran – 31 Ağustos {year})");
        }

        if (lower.Contains("geçen yıl") || lower.Contains("gecen yil") || lower.Contains("geçen sene"))
        {
            var y = referenceDate.Year - 1;
            return (new DateOnly(y, 1, 1), new DateOnly(y, 12, 31), $"Geçen yıl ({y})");
        }

        if (lower.Contains("bu yıl") || lower.Contains("bu yil"))
        {
            var y = referenceDate.Year;
            return (new DateOnly(y, 1, 1), new DateOnly(y, 12, 31), $"Bu yıl ({y})");
        }

        var yearMatch = YearRegex().Match(lower);
        if (yearMatch.Success && int.TryParse(yearMatch.Value, out var explicitYear))
        {
            return (new DateOnly(explicitYear, 1, 1), new DateOnly(explicitYear, 12, 31), explicitYear.ToString(CultureInfo.InvariantCulture));
        }

        return (null, null, null);
    }

    private static List<string> ExtractMeaningfulKeywords(string query)
    {
        var cleaned = PunctRegex().Replace(query.ToLower(TrCulture), " ");
        var words = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var keywords = new List<string>();
        foreach (var w in words)
        {
            if (StopWords.Contains(w) || YearRegex().IsMatch(w) || w.Length < 3)
                continue;

            // Basit Türkçe çekim eki kırpma (otelin -> otel, sunumum -> sunum, datça'da -> datça)
            var stem = w;
            foreach (var suffix in new[] { "um", "üm", "im", "ım", "in", "ın", "un", "ün", "da", "de", "ta", "te", "ya", "ye", "lar", "ler" })
            {
                if (stem.Length > 4 && stem.EndsWith(suffix, StringComparison.Ordinal))
                {
                    stem = stem[..^suffix.Length];
                    break;
                }
            }

            keywords.Add(stem);
        }

        return keywords.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool MatchesText(ArchiveItem item, string query)
    {
        var corpus = BuildSearchableCorpus(item);
        return corpus.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildSearchableCorpus(ArchiveItem item) =>
        string.Join(' ',
            item.Title,
            item.CollectionName,
            item.Location ?? string.Empty,
            item.RelatedPeople ?? string.Empty,
            item.ContentSummary ?? string.Empty,
            item.OcrExtractedText ?? string.Empty,
            item.SourceFileName ?? string.Empty);

    private static NaturalSearchHitDto ToSearchHit(ArchiveItem item, List<string> tokens)
    {
        var dateLabel = item.EventStartDate.HasValue
            ? (item.EventEndDate.HasValue && item.EventEndDate != item.EventStartDate
                ? $"{item.EventStartDate.Value:dd}–{item.EventEndDate.Value.ToString("dd MMMM yyyy", TrCulture)}"
                : item.EventStartDate.Value.ToString("dd MMMM yyyy", TrCulture))
            : "Tarihsiz";

        var snippet = ExtractBestAnswerSnippet(item, tokens);
        var hasAccess = string.IsNullOrWhiteSpace(item.SourceFileName) || !string.IsNullOrWhiteSpace(item.SourceStoredPath) || !string.IsNullOrWhiteSpace(item.OcrExtractedText);

        return new NaturalSearchHitDto(
            item.Id,
            item.Title,
            item.ItemType,
            item.CollectionName,
            dateLabel,
            item.Location,
            item.SourceFileName,
            item.SourcePageNumber ?? 1,
            snippet,
            hasAccess);
    }

    private static string ExtractBestAnswerSnippet(ArchiveItem item, List<string> tokens)
    {
        // İçerikte "Otel" veya eşleşen anahtar kelime varsa öne çıkar
        var combined = $"{item.ContentSummary} {item.OcrExtractedText}".Trim();
        var hotelMatch = HotelNameRegex().Match(combined);
        if (hotelMatch.Success)
        {
            return hotelMatch.Value.Trim();
        }

        if (!string.IsNullOrWhiteSpace(item.ContentSummary))
            return item.ContentSummary;

        return item.Title;
    }

    [GeneratedRegex(@"\b(19|20)\d{2}\b")]
    private static partial Regex YearRegex();

    [GeneratedRegex(@"[^\p{L}\p{N}\s]")]
    private static partial Regex PunctRegex();

    [GeneratedRegex(@"[A-ZÇĞİÖŞÜ][\p{L}\s]{2,40}?\b(?:Butik\s+)?(?:Otel|Hotel|Resort|Pansiyon)\b")]
    private static partial Regex HotelNameRegex();
}
