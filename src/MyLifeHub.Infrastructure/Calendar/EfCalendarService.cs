using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Application.Modules.Calendar;
using MyLifeHub.Domain.Modules.Calendar;
using MyLifeHub.Domain.Modules.Knowledge;
using MyLifeHub.Infrastructure.Persistence;

namespace MyLifeHub.Infrastructure.Calendar;

/// <summary>
/// Modül 4 (FR-TAK-01 .. FR-TAK-07, NFR-YER-01, KT-02, KT-04):
/// Kategori filtreli günlük/haftalık takvim, Türkçe doğal dil tarih çözümü, çakışma ve alternatif saat önerisi,
/// dinamik hatırlatma yönetimi, Kişisel Bilgi Merkezi arşivi ve ICS dış takvim eşitleme.
/// </summary>
public sealed partial class EfCalendarService : ICalendarService
{
    private static readonly CultureInfo TrCulture = new("tr-TR");

    private readonly MyLifeHubDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly UserProfileOptions _userProfile;

    public EfCalendarService(
        MyLifeHubDbContext db,
        ICurrentUserService currentUser,
        IOptions<UserProfileOptions> userProfile)
    {
        _db = db;
        _currentUser = currentUser;
        _userProfile = userProfile.Value;
    }

    public async Task<CalendarDashboardDto> GetCalendarViewAsync(
        DateOnly? referenceDate = null,
        string viewMode = "week",
        EventCategory? categoryFilter = null,
        string? timeZoneId = null,
        CancellationToken cancellationToken = default)
    {
        var tz = ResolveTimeZone(timeZoneId);
        var effectiveTzId = tz.Id;
        var todayLocal = referenceDate ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz));

        var diffToMonday = ((int)todayLocal.DayOfWeek + 6) % 7;
        var weekStart = todayLocal.AddDays(-diffToMonday);
        var weekEnd = weekStart.AddDays(6);

        var rangeStartDate = string.Equals(viewMode, "day", StringComparison.OrdinalIgnoreCase) ? todayLocal : weekStart;
        var rangeEndDate = string.Equals(viewMode, "day", StringComparison.OrdinalIgnoreCase) ? todayLocal : weekEnd;

        var rangeStartUtc = new DateTimeOffset(rangeStartDate.ToDateTime(TimeOnly.MinValue), tz.GetUtcOffset(rangeStartDate.ToDateTime(TimeOnly.MinValue))).ToUniversalTime();
        var rangeEndUtc = new DateTimeOffset(rangeEndDate.AddDays(1).ToDateTime(TimeOnly.MinValue), tz.GetUtcOffset(rangeEndDate.AddDays(1).ToDateTime(TimeOnly.MinValue))).ToUniversalTime();

        var ownerId = _currentUser.UserId;
        var query = _db.CalendarEvents
            .AsNoTracking()
            .Where(e => e.OwnerUserId == ownerId && !e.IsDeleted);

        if (categoryFilter.HasValue)
        {
            query = query.Where(e => e.Category == categoryFilter.Value);
        }

        var allUserEvents = await query
            .Where(e => e.EndAt > rangeStartUtc && e.StartAt < rangeEndUtc)
            .OrderBy(e => e.StartAt)
            .ToListAsync(cancellationToken);

        var views = allUserEvents.Select(e => ToViewDto(e, tz)).ToList();

        var nowUtc = DateTimeOffset.UtcNow;
        var upcomingReminders = await _db.CalendarEvents
            .AsNoTracking()
            .Where(e => e.OwnerUserId == ownerId && !e.IsDeleted && !e.ReminderCancelled && e.ReminderAtUtc != null && e.StartAt >= nowUtc.AddHours(-2))
            .OrderBy(e => e.ReminderAtUtc)
            .Take(10)
            .ToListAsync(cancellationToken);

        return new CalendarDashboardDto(
            todayLocal,
            weekStart,
            weekEnd,
            viewMode,
            categoryFilter,
            effectiveTzId,
            views,
            upcomingReminders.Select(e => ToViewDto(e, tz)).ToList(),
            null);
    }

    public async Task<CalendarEventViewDto?> GetEventByIdAsync(
        Guid eventId,
        string? timeZoneId = null,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var ev = await _db.CalendarEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == eventId && e.OwnerUserId == ownerId && !e.IsDeleted, cancellationToken);

        if (ev is null) return null;
        return ToViewDto(ev, ResolveTimeZone(timeZoneId));
    }

    public async Task<ConflictCheckResult> CheckConflictsAndSuggestSlotAsync(
        DateTimeOffset startLocal,
        DateTimeOffset endLocal,
        Guid? excludeEventId = null,
        string? timeZoneId = null,
        CancellationToken cancellationToken = default)
    {
        var tz = ResolveTimeZone(timeZoneId);
        var startUtc = NormalizeToOffset(startLocal, tz).ToUniversalTime();
        var endUtc = NormalizeToOffset(endLocal, tz).ToUniversalTime();
        var duration = endUtc - startUtc;
        if (duration <= TimeSpan.Zero)
        {
            return new ConflictCheckResult(false, [], null, null);
        }

        var ownerId = _currentUser.UserId;
        // Sınır kuralı (FR-TAK-04): 16.00'da başlayan etkinlik 16.00'da bitenle çakışmaz (strict < and >)
        var dayStartUtc = startUtc.AddHours(-12);
        var dayEndUtc = endUtc.AddHours(24);

        var candidateEvents = await _db.CalendarEvents
            .AsNoTracking()
            .Where(e => e.OwnerUserId == ownerId && !e.IsDeleted && (!excludeEventId.HasValue || e.Id != excludeEventId.Value))
            .Where(e => e.EndAt > dayStartUtc && e.StartAt < dayEndUtc)
            .OrderBy(e => e.StartAt)
            .ToListAsync(cancellationToken);

        var conflicts = candidateEvents
            .Where(e => e.StartAt < endUtc && e.EndAt > startUtc)
            .Select(e => ToViewDto(e, tz))
            .ToList();

        if (conflicts.Count == 0)
        {
            return new ConflictCheckResult(false, [], null, null);
        }

        // Alternatif boş saat öner: çakışan son etkinliğin bitiminden itibaren ilk uygun boşluğu bul
        var probeStartUtc = conflicts.Max(c => c.EndLocal.ToUniversalTime());
        var searchLimitUtc = probeStartUtc.AddHours(12);

        while (probeStartUtc + duration <= searchLimitUtc)
        {
            var probeEndUtc = probeStartUtc + duration;
            var overlapping = candidateEvents.FirstOrDefault(e => e.StartAt < probeEndUtc && e.EndAt > probeStartUtc);
            if (overlapping is null)
            {
                var suggestedStartLocal = TimeZoneInfo.ConvertTime(probeStartUtc, tz);
                var suggestedEndLocal = TimeZoneInfo.ConvertTime(probeEndUtc, tz);
                return new ConflictCheckResult(true, conflicts, suggestedStartLocal, suggestedEndLocal);
            }

            probeStartUtc = overlapping.EndAt;
        }

        return new ConflictCheckResult(true, conflicts, null, null);
    }

    public async Task<CalendarOperationResult> SaveEventAsync(
        SaveCalendarEventRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return new CalendarOperationResult(false, "Etkinlik başlığı zorunludur.");
        }

        var tz = ResolveTimeZone(request.TimeZoneId);
        var startLocal = NormalizeToOffset(request.StartLocal, tz);
        var endLocal = NormalizeToOffset(request.EndLocal, tz);

        // FR-TAK-01: Başlangıçtan önce veya aynı anda biten kayıt kaydedilemez
        if (endLocal <= startLocal)
        {
            return new CalendarOperationResult(false, "Etkinlik bitiş zamanı başlangıç zamanından sonra olmalıdır (FR-TAK-01).");
        }

        // FR-TAK-04: Çakışma kontrolü ve alternatif öneri
        var conflict = await CheckConflictsAndSuggestSlotAsync(startLocal, endLocal, request.Id, tz.Id, cancellationToken);
        if (conflict.HasConflict && !request.AllowConflict)
        {
            var altMsg = conflict.SuggestedStartLocal.HasValue
                ? $" Önerilen boş saat: {conflict.SuggestedStartLocal.Value:HH:mm}–{conflict.SuggestedEndLocal!.Value:HH:mm}."
                : string.Empty;
            return new CalendarOperationResult(
                false,
                $"Seçilen zaman aralığı '{conflict.ConflictingEvents[0].Title}' etkinliğiyle çakışıyor.{altMsg}",
                Conflict: conflict);
        }

        var ownerId = _currentUser.UserId;
        var startUtc = startLocal.ToUniversalTime();
        var endUtc = endLocal.ToUniversalTime();
        var reminderMinutes = request.ReminderMinutesBefore is >= 0 ? request.ReminderMinutesBefore : null;
        DateTimeOffset? reminderUtc = reminderMinutes.HasValue ? startUtc.AddMinutes(-reminderMinutes.Value) : null;

        CalendarEvent? entity = null;
        if (request.Id is Guid id && id != Guid.Empty)
        {
            entity = await _db.CalendarEvents.FirstOrDefaultAsync(
                e => e.Id == id && e.OwnerUserId == ownerId && !e.IsDeleted,
                cancellationToken);
        }

        if (entity is null)
        {
            entity = new CalendarEvent
            {
                OwnerUserId = ownerId,
                Title = request.Title.Trim(),
                StartAt = startUtc,
                EndAt = endUtc,
                Category = request.Category,
                Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location.Trim(),
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                ReminderMinutesBefore = reminderMinutes,
                ReminderAtUtc = reminderUtc,
                ReminderCancelled = !reminderUtc.HasValue
            };
            _db.CalendarEvents.Add(entity);
        }
        else
        {
            entity.Title = request.Title.Trim();
            entity.StartAt = startUtc;
            entity.EndAt = endUtc;
            entity.Category = request.Category;
            entity.Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location.Trim();
            entity.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
            entity.ReminderMinutesBefore = reminderMinutes;
            entity.ReminderAtUtc = reminderUtc;
            entity.ReminderCancelled = !reminderUtc.HasValue;
            entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return new CalendarOperationResult(true, $"'{entity.Title}' takvime kaydedildi.", entity.Id);
    }

    public async Task<CalendarOperationResult> DeleteEventAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var entity = await _db.CalendarEvents.FirstOrDefaultAsync(
            e => e.Id == eventId && e.OwnerUserId == ownerId && !e.IsDeleted,
            cancellationToken);

        if (entity is null)
        {
            return new CalendarOperationResult(false, "Etkinlik bulunamadı.");
        }

        // FR-TAK-05: Silinen etkinliğin bekleyen hatırlatmasını iptal et
        entity.IsDeleted = true;
        entity.ReminderCancelled = true;
        entity.ReminderAtUtc = null;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
        return new CalendarOperationResult(true, $"'{entity.Title}' silindi ve bekleyen hatırlatması iptal edildi.");
    }

    public Task<NaturalLanguageEventDraft> ParseTurkishCommandAsync(
        string command,
        DateTimeOffset? referenceNowLocal = null,
        string? timeZoneId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return Task.FromResult(new NaturalLanguageEventDraft(false, string.Empty, DateTimeOffset.Now, DateTimeOffset.Now.AddHours(1), EventCategory.Work, _userProfile.TimeZoneId, "Lütfen bir planlama komutu yazın."));
        }

        var tz = ResolveTimeZone(timeZoneId);
        var nowLocal = referenceNowLocal.HasValue
            ? NormalizeToOffset(referenceNowLocal.Value, tz)
            : TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz);

        var text = command.Trim();
        var lower = text.ToLower(TrCulture);
        var targetDate = DateOnly.FromDateTime(nowLocal.DateTime);
        var remaining = text;

        // 1) Açık tarih (27.11.2026)
        var explicitDateMatch = ExplicitDateRegex().Match(remaining);
        if (explicitDateMatch.Success &&
            DateOnly.TryParseExact(explicitDateMatch.Value, ["dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy"], TrCulture, DateTimeStyles.None, out var parsedExplicit))
        {
            targetDate = parsedExplicit;
            remaining = remaining.Remove(explicitDateMatch.Index, explicitDateMatch.Length);
        }
        else if (lower.Contains("öbür gün"))
        {
            targetDate = targetDate.AddDays(2);
            remaining = Regex.Replace(remaining, @"öbür\s+gün", string.Empty, RegexOptions.IgnoreCase);
        }
        else if (lower.Contains("yarın"))
        {
            targetDate = targetDate.AddDays(1);
            remaining = Regex.Replace(remaining, @"yarın", string.Empty, RegexOptions.IgnoreCase);
        }
        else if (lower.Contains("bugün"))
        {
            remaining = Regex.Replace(remaining, @"bugün", string.Empty, RegexOptions.IgnoreCase);
        }
        else
        {
            // 2) Haftanın günü ("Cuma", "Pazartesi", vb.)
            var dayMap = new (string Name, DayOfWeek Day)[]
            {
                ("pazartesi", DayOfWeek.Monday),
                ("salı", DayOfWeek.Tuesday),
                ("çarşamba", DayOfWeek.Wednesday),
                ("perşembe", DayOfWeek.Thursday),
                ("cuma", DayOfWeek.Friday),
                ("cumartesi", DayOfWeek.Saturday),
                ("pazar", DayOfWeek.Sunday)
            };

            foreach (var (name, dow) in dayMap)
            {
                var dayRegex = new Regex($@"\b{name}(?:ya|ye|sı|si|ı|i|'?(?:da|de|ta|te))?\b", RegexOptions.IgnoreCase);
                var m = dayRegex.Match(remaining);
                if (m.Success)
                {
                    var delta = ((int)dow - (int)targetDate.DayOfWeek + 7) % 7;
                    if (delta == 0 && lower.Contains("haftaya")) delta = 7;
                    targetDate = targetDate.AddDays(delta);
                    remaining = remaining.Remove(m.Index, m.Length);
                    break;
                }
            }
        }

        // 3) Saat çözümü (14.00'te, 14:30, saat 15)
        var time = new TimeOnly(9, 0);
        var timeMatch = TurkishTimeRegex().Match(remaining);
        if (timeMatch.Success)
        {
            var hour = int.Parse(timeMatch.Groups["h"].Value, CultureInfo.InvariantCulture);
            var min = timeMatch.Groups["m"].Success ? int.Parse(timeMatch.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
            if (hour is >= 0 and <= 23 && min is >= 0 and <= 59)
            {
                time = new TimeOnly(hour, min);
            }
            remaining = remaining.Remove(timeMatch.Index, timeMatch.Length);
        }

        // 4) Kategori ipucu
        var category = EventCategory.Work;
        if (lower.Contains("aile") || lower.Contains("yıldönümü") || lower.Contains("doğum günü") || lower.Contains("okul") || lower.Contains("anne"))
            category = EventCategory.Family;
        else if (lower.Contains("kişisel") || lower.Contains("yürüyüş") || lower.Contains("spor") || lower.Contains("doktor") || lower.Contains("kahve"))
            category = EventCategory.Personal;

        // 5) Kalan kelimelerden temiz başlık üret
        var cleanTitle = Regex.Replace(remaining, @"\b(saat|tarihinde|günü|için|haftaya)\b", string.Empty, RegexOptions.IgnoreCase);
        cleanTitle = Regex.Replace(cleanTitle, @"\s{2,}", " ").Trim(' ', '-', ',', '.', '\'');
        if (string.IsNullOrWhiteSpace(cleanTitle))
        {
            cleanTitle = "Planlanan etkinlik";
        }
        else
        {
            cleanTitle = char.ToUpper(cleanTitle[0], TrCulture) + cleanTitle[1..];
        }

        var localDt = targetDate.ToDateTime(time);
        var startLocal = new DateTimeOffset(localDt, tz.GetUtcOffset(localDt));
        var endLocal = startLocal.AddHours(1);

        return Task.FromResult(new NaturalLanguageEventDraft(
            IsSuccess: true,
            Title: cleanTitle,
            StartLocal: startLocal,
            EndLocal: endLocal,
            SuggestedCategory: category,
            TimeZoneId: tz.Id));
    }

    public async Task<CalendarOperationResult> ArchiveEventToKnowledgeHubAsync(
        Guid eventId,
        bool markAsShareable = false,
        string? collectionName = null,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var ev = await _db.CalendarEvents.FirstOrDefaultAsync(
            e => e.Id == eventId && e.OwnerUserId == ownerId && !e.IsDeleted,
            cancellationToken);

        if (ev is null)
        {
            return new CalendarOperationResult(false, "Arşivlenecek etkinlik bulunamadı.");
        }

        // FR-TAK-06: İkinci kez bağlandığında yeni kopya oluşmaz (idempotent)
        var existingArchive = await _db.ArchiveItems.FirstOrDefaultAsync(
            a => a.OwnerUserId == ownerId && !a.IsDeleted && a.LinkedCalendarEventId == ev.Id,
            cancellationToken);

        if (existingArchive is not null)
        {
            if (markAsShareable && !existingArchive.IsShareable)
            {
                existingArchive.IsShareable = true;
                existingArchive.UpdatedAtUtc = DateTimeOffset.UtcNow;
                await _db.SaveChangesAsync(cancellationToken);
            }

            ev.IsArchivedToKnowledgeHub = true;
            ev.LinkedArchiveItemId = existingArchive.Id;
            await _db.SaveChangesAsync(cancellationToken);

            return new CalendarOperationResult(true, $"'{ev.Title}' zaten Kişisel Bilgi Merkezi'ne bağlı; mükerrer kopya oluşturulmadı (FR-TAK-06).", ev.Id, LinkedArchiveItemId: existingArchive.Id);
        }

        var tz = ResolveTimeZone(null);
        var startLocal = TimeZoneInfo.ConvertTime(ev.StartAt, tz);
        var endLocal = TimeZoneInfo.ConvertTime(ev.EndAt, tz);

        var archive = new ArchiveItem
        {
            OwnerUserId = ownerId,
            Title = ev.Title,
            ItemType = ArchiveItemType.Activity,
            CollectionName = string.IsNullOrWhiteSpace(collectionName)
                ? (ev.Category == EventCategory.Work ? "Kariyer" : ev.Category == EventCategory.Family ? "Aile" : "Genel")
                : collectionName.Trim(),
            EventStartDate = DateOnly.FromDateTime(startLocal.DateTime),
            EventEndDate = DateOnly.FromDateTime(endLocal.DateTime),
            Location = ev.Location,
            ContentSummary = string.IsNullOrWhiteSpace(ev.Notes) ? $"{startLocal:dd MMMM yyyy HH:mm} etkinliği." : ev.Notes,
            LinkedCalendarEventId = ev.Id,
            LinkedContactPersonId = ev.LinkedContactPersonId,
            IsShareable = markAsShareable
        };

        _db.ArchiveItems.Add(archive);
        ev.IsArchivedToKnowledgeHub = true;
        ev.LinkedArchiveItemId = archive.Id;
        ev.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);
        return new CalendarOperationResult(true, $"'{ev.Title}' Kişisel Bilgi Merkezi'ne aktarıldı.", ev.Id, LinkedArchiveItemId: archive.Id);
    }

    public async Task<CalendarOperationResult> SyncExternalIcsAsync(
        string sourceName,
        string icsContent,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(icsContent))
        {
            return new CalendarOperationResult(false, "ICS içeriği boş olamaz.");
        }

        var ownerId = _currentUser.UserId;
        var cleanSource = string.IsNullOrWhiteSpace(sourceName) ? "Harici Takvim" : sourceName.Trim();
        var tz = ResolveTimeZone(null);

        var matches = VEventBlockRegex().Matches(icsContent);
        if (matches.Count == 0)
        {
            return new CalendarOperationResult(false, "ICS içinde geçerli VEVENT kaydı bulunamadı.");
        }

        var existingExternal = await _db.CalendarEvents
            .Where(e => e.OwnerUserId == ownerId && !e.IsDeleted && e.ExternalSourceName == cleanSource && e.ExternalEventId != null)
            .ToDictionaryAsync(e => e.ExternalEventId!, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var createdOrUpdated = 0;
        foreach (Match match in matches)
        {
            var block = match.Groups[1].Value;
            var uid = ExtractIcsProperty(block, "UID");
            var summary = ExtractIcsProperty(block, "SUMMARY");
            var dtStartRaw = ExtractIcsProperty(block, "DTSTART");
            var dtEndRaw = ExtractIcsProperty(block, "DTEND");
            var location = ExtractIcsProperty(block, "LOCATION");
            var description = ExtractIcsProperty(block, "DESCRIPTION");

            if (string.IsNullOrWhiteSpace(uid) || string.IsNullOrWhiteSpace(summary) || !TryParseIcsDateTime(dtStartRaw, tz, out var startUtc))
            {
                continue;
            }

            if (!TryParseIcsDateTime(dtEndRaw, tz, out var endUtc) || endUtc <= startUtc)
            {
                endUtc = startUtc.AddHours(1);
            }

            // FR-TAK-07: Aynı dış kimlikle gelen etkinlik güncellenir, yeni kopya oluşturulmaz
            if (existingExternal.TryGetValue(uid, out var existing))
            {
                existing.Title = summary;
                existing.StartAt = startUtc;
                existing.EndAt = endUtc;
                existing.Location = location;
                existing.Notes = description;
                existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
            }
            else
            {
                var created = new CalendarEvent
                {
                    OwnerUserId = ownerId,
                    Title = summary,
                    StartAt = startUtc,
                    EndAt = endUtc,
                    Category = EventCategory.Work,
                    Location = location,
                    Notes = description,
                    ExternalSourceName = cleanSource,
                    ExternalEventId = uid,
                    ReminderMinutesBefore = 30,
                    ReminderAtUtc = startUtc.AddMinutes(-30)
                };
                _db.CalendarEvents.Add(created);
                existingExternal[uid] = created;
            }
            createdOrUpdated++;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return new CalendarOperationResult(true, $"'{cleanSource}' kaynağından {createdOrUpdated} etkinlik eşitlendi.");
    }

    public async Task<CalendarOperationResult> LoadSampleDataAsync(
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        if (await _db.CalendarEvents.AnyAsync(e => e.OwnerUserId == ownerId && !e.IsDeleted, cancellationToken))
        {
            return new CalendarOperationResult(false, "Takvimde zaten etkinlikler mevcut.");
        }

        var tz = ResolveTimeZone(null);
        var today = referenceDate ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz));
        var diffToMonday = ((int)today.DayOfWeek + 6) % 7;
        var mon = today.AddDays(-diffToMonday);

        DateTimeOffset LocalAt(DateOnly d, int h, int m = 0)
        {
            var dt = d.ToDateTime(new TimeOnly(h, m));
            return new DateTimeOffset(dt, tz.GetUtcOffset(dt)).ToUniversalTime();
        }

        var events = new List<CalendarEvent>
        {
            new() { OwnerUserId = ownerId, Title = "Hafta açılışı", StartAt = LocalAt(mon, 9, 30), EndAt = LocalAt(mon, 10, 30), Category = EventCategory.Work, Location = "Ofis", ReminderMinutesBefore = 30, ReminderAtUtc = LocalAt(mon, 9, 0) },
            new() { OwnerUserId = ownerId, Title = "Bütçe oturumu", StartAt = LocalAt(mon.AddDays(1), 14, 0), EndAt = LocalAt(mon.AddDays(1), 15, 30), Category = EventCategory.Work, Location = "Toplantı Salonu B" },
            new() { OwnerUserId = ownerId, Title = "Deniz'in okul gösterisi", StartAt = LocalAt(mon.AddDays(2), 17, 30), EndAt = LocalAt(mon.AddDays(2), 19, 0), Category = EventCategory.Family, Location = "Okul Konferans Salonu" },
            new() { OwnerUserId = ownerId, Title = "Yürüyüş", StartAt = LocalAt(mon.AddDays(3), 12, 30), EndAt = LocalAt(mon.AddDays(3), 13, 30), Category = EventCategory.Personal, Location = "Park" },
            new() { OwnerUserId = ownerId, Title = "Birim toplantısı", StartAt = LocalAt(mon.AddDays(4), 15, 0), EndAt = LocalAt(mon.AddDays(4), 16, 0), Category = EventCategory.Work, Location = "Ana Salon" },
            new() { OwnerUserId = ownerId, Title = "Kamu Verisi Çalıştayı", StartAt = LocalAt(mon.AddDays(4), 10, 0), EndAt = LocalAt(mon.AddDays(4), 12, 0), Category = EventCategory.Work, Location = "Ankara Kongre Merkezi", Notes = "Açık kamu verisi sunumu" },
            new() { OwnerUserId = ownerId, Title = "Murat ile kahve", StartAt = LocalAt(mon.AddDays(6), 11, 0), EndAt = LocalAt(mon.AddDays(6), 12, 30), Category = EventCategory.Personal, Location = "Ankara" }
        };

        _db.CalendarEvents.AddRange(events);
        await _db.SaveChangesAsync(cancellationToken);
        return new CalendarOperationResult(true, "Haftalık örnek takvim etkinlikleri yüklendi.");
    }

    private TimeZoneInfo ResolveTimeZone(string? overrideTimeZoneId)
    {
        if (!string.IsNullOrWhiteSpace(overrideTimeZoneId))
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(overrideTimeZoneId.Trim());
            }
            catch (TimeZoneNotFoundException)
            {
                // Varsayılana düş
            }
        }
        return _userProfile.ResolveTimeZone();
    }

    private static DateTimeOffset NormalizeToOffset(DateTimeOffset input, TimeZoneInfo tz)
    {
        // Formdan gelen offset'siz yerel tarihi kullanıcının saat dilimine hizala
        return TimeZoneInfo.ConvertTime(input, tz);
    }

    private static CalendarEventViewDto ToViewDto(CalendarEvent e, TimeZoneInfo tz)
    {
        var startLocal = TimeZoneInfo.ConvertTime(e.StartAt, tz);
        var endLocal = TimeZoneInfo.ConvertTime(e.EndAt, tz);
        DateTimeOffset? remLocal = e.ReminderAtUtc.HasValue ? TimeZoneInfo.ConvertTime(e.ReminderAtUtc.Value, tz) : null;
        var label = e.Category switch
        {
            EventCategory.Work => "İş",
            EventCategory.Family => "Aile",
            EventCategory.Personal => "Kişisel",
            _ => "İş"
        };

        return new CalendarEventViewDto(
            e.Id, e.Title, startLocal, endLocal, e.Category, label,
            e.Location, e.Notes, e.ReminderMinutesBefore, remLocal,
            e.ReminderCancelled, e.IsArchivedToKnowledgeHub, e.LinkedArchiveItemId,
            e.LinkedContactPersonId, e.ExternalSourceName);
    }

    private static string? ExtractIcsProperty(string block, string propName)
    {
        var match = Regex.Match(block, $@"(?m)^{propName}(?:;[^:]*)?:(.*)$");
        return match.Success ? match.Groups[1].Value.Trim().Replace("\\n", "\n").Replace("\\,", ",") : null;
    }

    private static bool TryParseIcsDateTime(string? raw, TimeZoneInfo tz, out DateTimeOffset utc)
    {
        utc = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var clean = raw.Trim();

        if (clean.EndsWith('Z') && DateTimeOffset.TryParseExact(clean, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out utc))
            return true;

        if (DateTime.TryParseExact(clean, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var localDt))
        {
            utc = new DateTimeOffset(localDt, tz.GetUtcOffset(localDt)).ToUniversalTime();
            return true;
        }

        if (DateOnly.TryParseExact(clean, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateOnly))
        {
            var dt = dateOnly.ToDateTime(new TimeOnly(9, 0));
            utc = new DateTimeOffset(dt, tz.GetUtcOffset(dt)).ToUniversalTime();
            return true;
        }

        return false;
    }

    [GeneratedRegex(@"\b\d{1,2}[./]\d{1,2}[./]\d{4}\b")]
    private static partial Regex ExplicitDateRegex();

    [GeneratedRegex(@"(?:saat\s+)?(?<h>\d{1,2})(?:[.:](?<m>\d{2}))?(?:'?(?:te|ta|de|da|e|a))?", RegexOptions.IgnoreCase)]
    private static partial Regex TurkishTimeRegex();

    [GeneratedRegex(@"BEGIN:VEVENT\s*(.*?)\s*END:VEVENT", RegexOptions.Singleline)]
    private static partial Regex VEventBlockRegex();
}
