using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Application.Modules.Calendar;
using MyLifeHub.Application.Modules.Social;
using MyLifeHub.Domain.Modules.Calendar;
using MyLifeHub.Domain.Modules.Social;
using MyLifeHub.Infrastructure.Persistence;

namespace MyLifeHub.Infrastructure.Social;

/// <summary>
/// Modül 3 (FR-SOS-01 .. FR-SOS-06, KT-04, NFR-GIZ-01, NFR-AI-02):
/// Yakın çevre rehberi, tek seferlik/yıllık önemli günler, 30 günlük görünüm ve X gün öncesi bildirimler,
/// görüşme notları, takvimden boş zaman önerisi ve gizlilik uyumlu AI mesaj taslağı.
/// </summary>
public sealed class EfSocialService : ISocialService
{
    private static readonly CultureInfo TrCulture = new("tr-TR");

    private readonly MyLifeHubDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly ICalendarService _calendarService;
    private readonly IAiAssistantService _aiAssistant;
    private readonly UserProfileOptions _userProfile;

    public EfSocialService(
        MyLifeHubDbContext db,
        ICurrentUserService currentUser,
        ICalendarService calendarService,
        IAiAssistantService aiAssistant,
        IOptions<UserProfileOptions> userProfile)
    {
        _db = db;
        _currentUser = currentUser;
        _calendarService = calendarService;
        _aiAssistant = aiAssistant;
        _userProfile = userProfile.Value;
    }

    public async Task<SocialDashboardDto> GetDashboardAsync(
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default)
    {
        var today = referenceDate ?? DateOnly.FromDateTime(DateTime.Now);
        var ownerId = _currentUser.UserId;

        var contacts = await _db.ContactPersons
            .AsNoTracking()
            .Where(c => c.OwnerUserId == ownerId && !c.IsDeleted)
            .OrderBy(c => c.FullName)
            .ToListAsync(cancellationToken);

        var activeContacts = contacts.Where(c => !c.IsArchived).ToList();
        var archivedContacts = contacts.Where(c => c.IsArchived).ToList();

        var upcoming30 = await GetOccurrencesInRangeAsync(today, today.AddDays(30), cancellationToken);
        var dueNotifications = upcoming30.Where(x => x.IsNotificationDue).ToList();

        var notes = await _db.MeetingNotes
            .AsNoTracking()
            .Where(n => n.OwnerUserId == ownerId && !n.IsDeleted)
            .OrderByDescending(n => n.MeetingDate)
            .ToListAsync(cancellationToken);

        var events = await _db.CalendarEvents
            .AsNoTracking()
            .Where(e => e.OwnerUserId == ownerId && !e.IsDeleted)
            .OrderByDescending(e => e.StartAt)
            .ToListAsync(cancellationToken);

        var contactMap = contacts.ToDictionary(c => c.Id);
        var eventMap = events.ToDictionary(e => e.Id);

        var noteViews = notes.Select(n => new MeetingNoteViewDto(
            n.Id,
            n.ContactPersonId,
            contactMap.TryGetValue(n.ContactPersonId, out var c) ? c.FullName : "Kişi",
            n.LinkedCalendarEventId,
            n.LinkedCalendarEventId.HasValue && eventMap.TryGetValue(n.LinkedCalendarEventId.Value, out var ev) ? ev.Title : null,
            n.MeetingDate,
            n.Title,
            n.Notes)).ToList();

        return new SocialDashboardDto(
            activeContacts,
            archivedContacts,
            upcoming30,
            dueNotifications,
            noteViews,
            events);
    }

    public async Task<List<UpcomingImportantDateDto>> GetOccurrencesInRangeAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var contacts = await _db.ContactPersons
            .AsNoTracking()
            .Where(c => c.OwnerUserId == ownerId && !c.IsDeleted && !c.IsArchived)
            .ToDictionaryAsync(c => c.Id, cancellationToken);

        var dates = await _db.ImportantDates
            .AsNoTracking()
            .Where(d => d.OwnerUserId == ownerId && !d.IsDeleted)
            .ToListAsync(cancellationToken);

        var list = new List<UpcomingImportantDateDto>();

        foreach (var d in dates)
        {
            if (!contacts.TryGetValue(d.ContactPersonId, out var contact)) continue;

            if (d.Recurrence == ImportantDateRecurrence.OneTime)
            {
                if (d.Date >= fromDate && d.Date <= toDate)
                {
                    var daysRemaining = d.Date.DayNumber - fromDate.DayNumber;
                    list.Add(new UpcomingImportantDateDto(
                        d.Id, d.ContactPersonId, contact.FullName, contact.Relationship,
                        d.Title, d.Date, daysRemaining, d.Recurrence, d.ReminderDaysBefore,
                        daysRemaining <= d.ReminderDaysBefore, d.LinkedCalendarEventId));
                }
            }
            else
            {
                // Yıllık tekrar: aralık içindeki yıllar için tarih eşleşmesi
                for (var year = fromDate.Year; year <= toDate.Year; year++)
                {
                    var day = Math.Min(d.Date.Day, DateTime.DaysInMonth(year, d.Date.Month));
                    var occ = new DateOnly(year, d.Date.Month, day);
                    if (occ >= fromDate && occ <= toDate)
                    {
                        var daysRemaining = occ.DayNumber - fromDate.DayNumber;
                        list.Add(new UpcomingImportantDateDto(
                            d.Id, d.ContactPersonId, contact.FullName, contact.Relationship,
                            d.Title, occ, daysRemaining, d.Recurrence, d.ReminderDaysBefore,
                            daysRemaining <= d.ReminderDaysBefore, d.LinkedCalendarEventId));
                    }
                }
            }
        }

        return list.OrderBy(x => x.OccurrenceDate).ThenBy(x => x.ContactFullName).ToList();
    }

    public async Task<SocialOperationResult> SaveContactAsync(
        SaveContactRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            return new SocialOperationResult(false, "Kişi adı zorunludur.");
        }

        var ownerId = _currentUser.UserId;
        ContactPerson? entity = null;

        if (request.Id is Guid id && id != Guid.Empty)
        {
            entity = await _db.ContactPersons.FirstOrDefaultAsync(
                c => c.Id == id && c.OwnerUserId == ownerId && !c.IsDeleted,
                cancellationToken);
        }

        if (entity is null)
        {
            entity = new ContactPerson
            {
                OwnerUserId = ownerId,
                FullName = request.FullName.Trim(),
                Relationship = string.IsNullOrWhiteSpace(request.Relationship) ? "Yakını" : request.Relationship.Trim(),
                PrivateNotes = string.IsNullOrWhiteSpace(request.PrivateNotes) ? null : request.PrivateNotes.Trim()
            };
            _db.ContactPersons.Add(entity);
        }
        else
        {
            entity.FullName = request.FullName.Trim();
            entity.Relationship = string.IsNullOrWhiteSpace(request.Relationship) ? "Yakını" : request.Relationship.Trim();
            entity.PrivateNotes = string.IsNullOrWhiteSpace(request.PrivateNotes) ? null : request.PrivateNotes.Trim();
            entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return new SocialOperationResult(true, $"'{entity.FullName}' kaydedildi.", entity.Id);
    }

    public async Task<SocialOperationResult> SetContactArchivedAsync(
        Guid contactId,
        bool isArchived,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var entity = await _db.ContactPersons.FirstOrDefaultAsync(
            c => c.Id == contactId && c.OwnerUserId == ownerId && !c.IsDeleted,
            cancellationToken);

        if (entity is null)
        {
            return new SocialOperationResult(false, "Kişi bulunamadı.");
        }

        entity.IsArchived = isArchived;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        return new SocialOperationResult(
            true,
            isArchived
                ? $"'{entity.FullName}' arşivlendi (geçmiş etkinlik bağlantıları korunur)."
                : $"'{entity.FullName}' aktif listeye geri alındı.",
            entity.Id);
    }

    public async Task<SocialOperationResult> AddImportantDateAsync(
        AddImportantDateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return new SocialOperationResult(false, "Önemli gün başlığı zorunludur.");
        }

        var ownerId = _currentUser.UserId;
        var contactExists = await _db.ContactPersons.AnyAsync(
            c => c.Id == request.ContactPersonId && c.OwnerUserId == ownerId && !c.IsDeleted,
            cancellationToken);

        if (!contactExists)
        {
            return new SocialOperationResult(false, "Seçilen kişi bulunamadı.");
        }

        var record = new ImportantDateRecord
        {
            OwnerUserId = ownerId,
            ContactPersonId = request.ContactPersonId,
            Title = request.Title.Trim(),
            Date = request.Date,
            Recurrence = request.Recurrence,
            ReminderDaysBefore = Math.Clamp(request.ReminderDaysBefore, 0, 60)
        };

        _db.ImportantDates.Add(record);
        await _db.SaveChangesAsync(cancellationToken);

        return new SocialOperationResult(true, $"'{record.Title}' önemli gün olarak eklendi.", record.Id);
    }

    public async Task<SocialOperationResult> AddMeetingNoteAsync(
        AddMeetingNoteRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return new SocialOperationResult(false, "Görüşme başlığı zorunludur.");
        }

        var ownerId = _currentUser.UserId;
        var contact = await _db.ContactPersons.FirstOrDefaultAsync(
            c => c.Id == request.ContactPersonId && c.OwnerUserId == ownerId && !c.IsDeleted,
            cancellationToken);

        if (contact is null)
        {
            return new SocialOperationResult(false, "Kişi bulunamadı.");
        }

        Guid? eventId = request.LinkedCalendarEventId;
        if (eventId.HasValue)
        {
            var ev = await _db.CalendarEvents.FirstOrDefaultAsync(
                e => e.Id == eventId.Value && e.OwnerUserId == ownerId && !e.IsDeleted,
                cancellationToken);
            if (ev is null)
            {
                eventId = null;
            }
            else
            {
                ev.LinkedContactPersonId = contact.Id;
                ev.UpdatedAtUtc = DateTimeOffset.UtcNow;
            }
        }

        var note = new MeetingNoteRecord
        {
            OwnerUserId = ownerId,
            ContactPersonId = contact.Id,
            LinkedCalendarEventId = eventId,
            MeetingDate = request.MeetingDate,
            Title = request.Title.Trim(),
            Notes = request.Notes.Trim()
        };

        _db.MeetingNotes.Add(note);
        await _db.SaveChangesAsync(cancellationToken);

        return new SocialOperationResult(true, $"'{note.Title}' görüşme notu kaydedildi.", note.Id);
    }

    public async Task<List<FreeTimeSlotDto>> SuggestFreeSlotsForImportantDateAsync(
        Guid importantDateId,
        int durationMinutes = 90,
        string? timeZoneId = null,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var important = await _db.ImportantDates.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == importantDateId && d.OwnerUserId == ownerId && !d.IsDeleted, cancellationToken);

        if (important is null) return [];

        var tz = string.IsNullOrWhiteSpace(timeZoneId)
            ? _userProfile.ResolveTimeZone()
            : TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz));
        var targetDate = important.Date;
        if (important.Recurrence == ImportantDateRecurrence.Yearly && targetDate < today)
        {
            var year = today.Year;
            var day = Math.Min(important.Date.Day, DateTime.DaysInMonth(year, important.Date.Month));
            var candidate = new DateOnly(year, important.Date.Month, day);
            if (candidate < today)
            {
                year++;
                day = Math.Min(important.Date.Day, DateTime.DaysInMonth(year, important.Date.Month));
                candidate = new DateOnly(year, important.Date.Month, day);
            }
            targetDate = candidate;
        }

        var dayView = await _calendarService.GetCalendarViewAsync(targetDate, "day", null, tz.Id, cancellationToken);
        var duration = TimeSpan.FromMinutes(Math.Clamp(durationMinutes, 30, 240));
        var slots = new List<FreeTimeSlotDto>();

        // 09.00 – 21.00 arası aday başlangıç saatleri (dolu aralıklar elenir - FR-SOS-05)
        var candidateHours = new[] { 10, 12, 14, 16, 18, 19 };
        foreach (var h in candidateHours)
        {
            var dt = targetDate.ToDateTime(new TimeOnly(h, 0));
            var slotStart = new DateTimeOffset(dt, tz.GetUtcOffset(dt));
            var slotEnd = slotStart + duration;

            var overlaps = dayView.Events.Any(e => e.StartLocal < slotEnd && e.EndLocal > slotStart);
            if (!overlaps)
            {
                slots.Add(new FreeTimeSlotDto(
                    slotStart,
                    slotEnd,
                    $"{targetDate.ToString("dd MMMM yyyy", TrCulture)} · {slotStart:HH:mm} – {slotEnd:HH:mm}"));
            }
        }

        return slots;
    }

    public async Task<SocialOperationResult> CreateMeetingFromSuggestionAsync(
        Guid importantDateId,
        DateTimeOffset startLocal,
        DateTimeOffset endLocal,
        string? title = null,
        string? location = null,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var important = await _db.ImportantDates
            .FirstOrDefaultAsync(d => d.Id == importantDateId && d.OwnerUserId == ownerId && !d.IsDeleted, cancellationToken);

        if (important is null)
        {
            return new SocialOperationResult(false, "Önemli gün kaydı bulunamadı.");
        }

        var contact = await _db.ContactPersons.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == important.ContactPersonId && c.OwnerUserId == ownerId, cancellationToken);

        var eventTitle = string.IsNullOrWhiteSpace(title)
            ? $"{important.Title} ({contact?.FullName ?? "Aile"})"
            : title.Trim();

        // KT-04: Seçilen saat Aile kategorisinde takvim etkinliği olarak kaydedilir
        var saveRes = await _calendarService.SaveEventAsync(
            new SaveCalendarEventRequest(
                Id: null,
                Title: eventTitle,
                StartLocal: startLocal,
                EndLocal: endLocal,
                Category: EventCategory.Family,
                Location: location,
                Notes: $"Sosyal modülünden oluşturuldu ({important.Title})."),
            cancellationToken);

        if (!saveRes.IsSuccess || !saveRes.EventId.HasValue)
        {
            return new SocialOperationResult(false, saveRes.Message);
        }

        important.LinkedCalendarEventId = saveRes.EventId;
        important.UpdatedAtUtc = DateTimeOffset.UtcNow;

        var calEv = await _db.CalendarEvents.FirstOrDefaultAsync(e => e.Id == saveRes.EventId.Value, cancellationToken);
        if (calEv is not null)
        {
            calEv.LinkedContactPersonId = important.ContactPersonId;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return new SocialOperationResult(true, $"'{eventTitle}' Aile kategorisinde takvime eklendi.", saveRes.EventId);
    }

    public async Task<MessageDraftResult> GenerateMessageDraftAsync(
        Guid contactId,
        string occasion,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var contact = await _db.ContactPersons.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == contactId && c.OwnerUserId == ownerId && !c.IsDeleted, cancellationToken);

        if (contact is null)
        {
            return new MessageDraftResult(false, string.Empty, "Kişi bulunamadı.");
        }

        var cleanOccasion = string.IsNullOrWhiteSpace(occasion) ? "Doğum günü" : occasion.Trim();

        // NFR-GIZ-01: PrivateNotes kesinlikle harici AI sağlayıcısına gönderilmez!
        var allowedFields = new Dictionary<string, string>
        {
            ["KisiAdi"] = contact.FullName,
            ["IliskiTuru"] = contact.Relationship,
            ["EtkinlikKonusu"] = cleanOccasion
        };

        var aiResponse = await _aiAssistant.AskAsync(
            new AiPromptRequest(
                UserPrompt: $"{contact.FullName} için '{cleanOccasion}' vesilesiyle samimi, kısa ve düzenlenebilir bir Türkçe tebrik/buluşma mesajı taslağı yaz.",
                SystemInstruction: "Sen kullanıcının mesaj taslağı hazırlamasına yardım ediyorsun. Doğrudan gönderilecek mesaj metnini Türkçe, sıcak ve kısa üret; gönderme işlemini kullanıcıya bırak.",
                AllowedContextFields: allowedFields),
            cancellationToken);

        if (aiResponse.IsSuccess && !string.IsNullOrWhiteSpace(aiResponse.Content))
        {
            return new MessageDraftResult(true, aiResponse.Content.Trim(), "Yapay zekâ tarafından düzenlenebilir taslak oluşturuldu (otomatik gönderilmez).");
        }

        // NFR-AI-02: AI erişilemediğinde anlaşılır bilgi + kullanılabilir yerel taslak şablonu
        var firstName = contact.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? contact.FullName;
        var fallbackDraft = cleanOccasion.Contains("doğum", StringComparison.OrdinalIgnoreCase)
            ? $"Sevgili {firstName}, doğum günün kutlu olsun! Yeni yaşında sağlık, huzur ve mutluluk dilerim. Uygun bir zamanda bir kahve içip kutlayalım."
            : $"Merhaba {firstName}, {cleanOccasion} vesilesiyle iyi dileklerimi paylaşmak istedim. Müsait olduğunda görüşmek üzere!";

        return new MessageDraftResult(
            true,
            fallbackDraft,
            $"AI erişilemediği için yerel düzenlenebilir taslak hazırlandı ({aiResponse.ErrorMessage ?? "çevrimdışı şablon"}).");
    }

    public async Task<SocialOperationResult> LoadSampleDataAsync(
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        if (await _db.ContactPersons.AnyAsync(c => c.OwnerUserId == ownerId && !c.IsDeleted, cancellationToken))
        {
            return new SocialOperationResult(false, "Yakın çevre kayıtları zaten mevcut.");
        }

        var today = referenceDate ?? DateOnly.FromDateTime(DateTime.Now);
        var elif = new ContactPerson { OwnerUserId = ownerId, FullName = "Elif KAMA", Relationship = "Eşi", PrivateNotes = "Çiçek tercihleri: beyaz orkide" };
        var deniz = new ContactPerson { OwnerUserId = ownerId, FullName = "Deniz KAMA", Relationship = "Çocuğu" };
        var murat = new ContactPerson { OwnerUserId = ownerId, FullName = "Murat Kaya", Relationship = "Arkadaşı", PrivateNotes = "Kahve buluşmalarını seviyor" };
        var anne = new ContactPerson { OwnerUserId = ownerId, FullName = "Ayşe KAMA", Relationship = "Annesi" };

        _db.ContactPersons.AddRange(elif, deniz, murat, anne);

        _db.ImportantDates.AddRange(
            new ImportantDateRecord { OwnerUserId = ownerId, ContactPersonId = elif.Id, Title = "Evlilik yıldönümü", Date = today.AddDays(5), Recurrence = ImportantDateRecurrence.Yearly, ReminderDaysBefore = 7 },
            new ImportantDateRecord { OwnerUserId = ownerId, ContactPersonId = anne.Id, Title = "Annemin doğum günü", Date = today.AddDays(10), Recurrence = ImportantDateRecurrence.Yearly, ReminderDaysBefore = 7 },
            new ImportantDateRecord { OwnerUserId = ownerId, ContactPersonId = deniz.Id, Title = "Deniz'in okul gösterisi", Date = today.AddDays(2), Recurrence = ImportantDateRecurrence.OneTime, ReminderDaysBefore = 3 });

        _db.MeetingNotes.Add(new MeetingNoteRecord
        {
            OwnerUserId = ownerId,
            ContactPersonId = murat.Id,
            MeetingDate = today.AddDays(-2),
            Title = "Murat ile kahve",
            Notes = "Ankara'da yeni proje fikirleri üzerine sohbet edildi."
        });

        await _db.SaveChangesAsync(cancellationToken);
        return new SocialOperationResult(true, "Yakın çevre kişileri, önemli günler ve görüşme notları yüklendi.");
    }
}
