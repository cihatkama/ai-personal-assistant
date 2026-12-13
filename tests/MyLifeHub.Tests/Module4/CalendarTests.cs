using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Application.Modules.Calendar;
using MyLifeHub.Domain.Modules.Calendar;
using MyLifeHub.Infrastructure.Calendar;
using MyLifeHub.Infrastructure.Persistence;
using MyLifeHub.Infrastructure.Storage;
using MyLifeHub.Infrastructure.Website;
using Xunit;

namespace MyLifeHub.Tests.Module4;

/// <summary>
/// Modül 4 (FR-TAK-01 .. FR-TAK-07, NFR-YER-01, KT-02) otomatik testleri.
/// </summary>
public sealed class CalendarTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly MyLifeHubDbContext _db;
    private readonly TestUser _user = new("cal-user-1");
    private readonly EfCalendarService _sut;
    private readonly string _tempRoot;

    public CalendarTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "mlh-cal-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);

        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<MyLifeHubDbContext>().UseSqlite(_connection).Options;
        _db = new MyLifeHubDbContext(options);
        _db.Database.EnsureCreated();

        var profile = Options.Create(new UserProfileOptions { FirstName = "Cihat", LastName = "KAMA", TimeZoneId = "Europe/Istanbul" });
        _sut = new EfCalendarService(_db, _user, profile);
    }

    [Fact]
    public async Task FR_TAK_01_RejectsEndBeforeStart_AndValidUpdateMovesEvent()
    {
        var invalidRes = await _sut.SaveEventAsync(new SaveCalendarEventRequest(
            null, "Hatalı Etkinlik",
            new DateTimeOffset(2026, 11, 24, 15, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 24, 14, 0, 0, TimeSpan.FromHours(3)),
            EventCategory.Work, null, null));

        Assert.False(invalidRes.IsSuccess);

        var okRes = await _sut.SaveEventAsync(new SaveCalendarEventRequest(
            null, "Bütçe Toplantısı",
            new DateTimeOffset(2026, 11, 24, 14, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 24, 15, 0, 0, TimeSpan.FromHours(3)),
            EventCategory.Work, "Ofis", null));
        Assert.True(okRes.IsSuccess);

        var updRes = await _sut.SaveEventAsync(new SaveCalendarEventRequest(
            okRes.EventId, "Bütçe Toplantısı",
            new DateTimeOffset(2026, 11, 24, 16, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 24, 17, 0, 0, TimeSpan.FromHours(3)),
            EventCategory.Work, "Ofis", null));
        Assert.True(updRes.IsSuccess);

        var loaded = await _sut.GetEventByIdAsync(okRes.EventId!.Value);
        Assert.Equal(16, loaded!.StartLocal.Hour);
    }

    [Fact]
    public async Task FR_TAK_02_And_NFR_YER_01_CategoryFilterAndTimeZoneConversion()
    {
        await _sut.SaveEventAsync(new SaveCalendarEventRequest(
            null, "İş Toplantısı",
            new DateTimeOffset(2026, 11, 25, 14, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 25, 15, 0, 0, TimeSpan.FromHours(3)),
            EventCategory.Work, "Ofis", null));

        await _sut.SaveEventAsync(new SaveCalendarEventRequest(
            null, "Okul Gösterisi",
            new DateTimeOffset(2026, 11, 25, 17, 30, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 25, 19, 0, 0, TimeSpan.FromHours(3)),
            EventCategory.Family, "Okul", "Detay notu"));

        var familyView = await _sut.GetCalendarViewAsync(new DateOnly(2026, 11, 25), "week", EventCategory.Family);
        var only = Assert.Single(familyView.Events);
        Assert.Equal("Okul Gösterisi", only.Title);
        Assert.Equal("Detay notu", only.Notes);

        // NFR-YER-01: Aynı etkinlik UTC saat diliminde 3 saat geride görünür (17:30 TRT -> 14:30 UTC)
        var utcView = await _sut.GetCalendarViewAsync(new DateOnly(2026, 11, 25), "week", EventCategory.Family, "UTC");
        Assert.Equal(14, utcView.Events[0].StartLocal.Hour);
        Assert.Equal(30, utcView.Events[0].StartLocal.Minute);
    }

    [Fact]
    public async Task FR_TAK_03_ParsesTurkishRelativeDayAndTime()
    {
        // Pazartesi 23.11.2026 tarihinde "Cuma 14.00'te toplantı" -> 27.11.2026 14:00
        var monday = new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.FromHours(3));
        var draft = await _sut.ParseTurkishCommandAsync("Cuma 14.00'te toplantı", monday);

        Assert.True(draft.IsSuccess);
        Assert.Equal(new DateOnly(2026, 11, 27), DateOnly.FromDateTime(draft.StartLocal.DateTime));
        Assert.Equal(14, draft.StartLocal.Hour);
        Assert.Equal(0, draft.StartLocal.Minute);
        Assert.Contains("Toplantı", draft.Title);
    }

    [Fact]
    public async Task FR_TAK_04_DetectsConflictSuggestsFreeSlotAndAllowsAdjacentBoundary()
    {
        await _sut.SaveEventAsync(new SaveCalendarEventRequest(
            null, "Birim Toplantısı",
            new DateTimeOffset(2026, 11, 27, 15, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 27, 16, 0, 0, TimeSpan.FromHours(3)),
            EventCategory.Work, null, null));

        // 15.00 - 15.30 çakışmalı ve 16.00 önerilmeli
        var conflictRes = await _sut.SaveEventAsync(new SaveCalendarEventRequest(
            null, "Görüşme",
            new DateTimeOffset(2026, 11, 27, 15, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 27, 15, 30, 0, TimeSpan.FromHours(3)),
            EventCategory.Work, null, null));

        Assert.False(conflictRes.IsSuccess);
        Assert.NotNull(conflictRes.Conflict);
        Assert.True(conflictRes.Conflict!.HasConflict);
        Assert.Equal(16, conflictRes.Conflict.SuggestedStartLocal!.Value.Hour);

        // 16.00'da başlayan etkinlik 16.00'da bitenle çakışmaz!
        var adjacentRes = await _sut.SaveEventAsync(new SaveCalendarEventRequest(
            null, "Görüşme",
            conflictRes.Conflict.SuggestedStartLocal.Value,
            conflictRes.Conflict.SuggestedEndLocal!.Value,
            EventCategory.Work, null, null));
        Assert.True(adjacentRes.IsSuccess);
    }

    [Fact]
    public async Task FR_TAK_05_ReminderMovesWithEventAndCancelsOnDelete()
    {
        var createRes = await _sut.SaveEventAsync(new SaveCalendarEventRequest(
            null, "Hatırlatmalı Etkinlik",
            new DateTimeOffset(2026, 11, 27, 15, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 27, 16, 0, 0, TimeSpan.FromHours(3)),
            EventCategory.Work, null, null, ReminderMinutesBefore: 30));

        var movedRes = await _sut.SaveEventAsync(new SaveCalendarEventRequest(
            createRes.EventId, "Hatırlatmalı Etkinlik",
            new DateTimeOffset(2026, 11, 27, 16, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 27, 17, 0, 0, TimeSpan.FromHours(3)),
            EventCategory.Work, null, null, ReminderMinutesBefore: 30));
        Assert.True(movedRes.IsSuccess);

        var loaded = await _sut.GetEventByIdAsync(createRes.EventId!.Value);
        Assert.Equal(15, loaded!.ReminderLocal!.Value.Hour);
        Assert.Equal(30, loaded.ReminderLocal.Value.Minute);

        await _sut.DeleteEventAsync(createRes.EventId.Value);
        var raw = await _db.CalendarEvents.AsNoTracking().FirstAsync(e => e.Id == createRes.EventId.Value);
        Assert.True(raw.IsDeleted);
        Assert.True(raw.ReminderCancelled);
    }

    [Fact]
    public async Task FR_TAK_06_And_KT_02_ArchiveIsIdempotentAndFeedsWebsiteStudioWhenShareable()
    {
        var evRes = await _sut.SaveEventAsync(new SaveCalendarEventRequest(
            null, "Kamu Verisi Çalıştayı",
            new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.FromHours(3)),
            EventCategory.Work, "Ankara", "Açık veri sunumu"));

        var arch1 = await _sut.ArchiveEventToKnowledgeHubAsync(evRes.EventId!.Value, markAsShareable: true);
        var arch2 = await _sut.ArchiveEventToKnowledgeHubAsync(evRes.EventId!.Value, markAsShareable: true);

        Assert.True(arch1.IsSuccess);
        Assert.True(arch2.IsSuccess);
        Assert.Equal(arch1.LinkedArchiveItemId, arch2.LinkedArchiveItemId);
        Assert.Equal(1, await _db.ArchiveItems.CountAsync());

        // KT-02: Site Stüdyosu'nda paylaşılabilir öneri olarak görünmeli
        var env = new FakeEnv(_tempRoot);
        var profile = Options.Create(new UserProfileOptions { FirstName = "Cihat", LastName = "KAMA" });
        var studio = new EfWebsiteStudioService(_db, _user, new CvParserService(), new LocalFileStorageService(env), new PublicCvDocxGenerator(), new FakeAi(), profile);
        var studioState = await studio.GetStudioStateAsync();

        Assert.Contains(studioState.ShareableRecords, r => r.Title == "Kamu Verisi Çalıştayı" && r.IsShareable);
    }

    [Fact]
    public async Task FR_TAK_07_ExternalIcsSyncUpdatesSameExternalIdWithoutDuplicates()
    {
        var icsV1 = """
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            UID:ext-meeting-100
            SUMMARY:Kurumsal Değerlendirme
            DTSTART:20261126T100000
            DTEND:20261126T110000
            LOCATION:Salon 1
            END:VEVENT
            END:VCALENDAR
            """;

        var icsV2 = """
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            UID:ext-meeting-100
            SUMMARY:Kurumsal Değerlendirme (Güncellendi)
            DTSTART:20261126T130000
            DTEND:20261126T140000
            LOCATION:Salon 2
            END:VEVENT
            END:VCALENDAR
            """;

        await _sut.SyncExternalIcsAsync("KurumTakvimi", icsV1);
        await _sut.SyncExternalIcsAsync("KurumTakvimi", icsV2);

        var all = await _db.CalendarEvents.Where(e => !e.IsDeleted).ToListAsync();
        var only = Assert.Single(all);
        Assert.Equal("Kurumsal Değerlendirme (Güncellendi)", only.Title);
        Assert.Equal("Salon 2", only.Location);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
        if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true);
    }

    private sealed class TestUser(string userId) : ICurrentUserService
    {
        public string UserId => userId;
        public bool IsAuthenticated => true;
    }

    private sealed class FakeAi : IAiAssistantService
    {
        public bool IsConfigured => false;
        public Task<AiPromptResponse> AskAsync(AiPromptRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiPromptResponse(false, string.Empty, "Kapalı"));
    }

    private sealed class FakeEnv(string root) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
