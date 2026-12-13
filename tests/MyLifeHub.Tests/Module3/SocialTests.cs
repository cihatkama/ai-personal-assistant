using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Application.Modules.Calendar;
using MyLifeHub.Application.Modules.Social;
using MyLifeHub.Domain.Modules.Calendar;
using MyLifeHub.Domain.Modules.Social;
using MyLifeHub.Infrastructure.Calendar;
using MyLifeHub.Infrastructure.Persistence;
using MyLifeHub.Infrastructure.Social;
using Xunit;

namespace MyLifeHub.Tests.Module3;

/// <summary>
/// Modül 3 (FR-SOS-01 .. FR-SOS-06, KT-04, NFR-GIZ-01) otomatik testleri.
/// </summary>
public sealed class SocialTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly MyLifeHubDbContext _db;
    private readonly TestUser _user = new("soc-user-1");
    private readonly FakeAi _fakeAi = new();
    private readonly EfCalendarService _calendar;
    private readonly EfSocialService _sut;

    public SocialTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<MyLifeHubDbContext>().UseSqlite(_connection).Options;
        _db = new MyLifeHubDbContext(options);
        _db.Database.EnsureCreated();

        var profile = Options.Create(new UserProfileOptions { FirstName = "Cihat", LastName = "KAMA", TimeZoneId = "Europe/Istanbul" });
        _calendar = new EfCalendarService(_db, _user, profile);
        _sut = new EfSocialService(_db, _user, _calendar, _fakeAi, profile);
    }

    [Fact]
    public async Task FR_SOS_01_And_04_ArchiveContactExcludesFromActiveListWhilePreservingLinkedEventHistory()
    {
        var contactRes = await _sut.SaveContactAsync(new SaveContactRequest(null, "Murat Kaya", "Arkadaşı", "Çok gizli özel not"));
        var evRes = await _calendar.SaveEventAsync(new SaveCalendarEventRequest(
            null, "Murat ile kahve",
            new DateTimeOffset(2026, 11, 29, 11, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.FromHours(3)),
            EventCategory.Personal, "Ankara", null));

        await _sut.AddMeetingNoteAsync(new AddMeetingNoteRequest(
            contactRes.CreatedEntityId!.Value, evRes.EventId, new DateOnly(2026, 11, 29), "Murat ile kahve", "Keyifli sohbet."));

        await _sut.SetContactArchivedAsync(contactRes.CreatedEntityId!.Value, true);

        var dash = await _sut.GetDashboardAsync(new DateOnly(2026, 11, 28));
        Assert.Empty(dash.ActiveContacts);
        Assert.Single(dash.ArchivedContacts);
        var note = Assert.Single(dash.MeetingNotes);
        Assert.Equal("Murat ile kahve", note.LinkedEventTitle);

        // Bağlı etkinlik takvimde de görünmeye devam eder
        var calEv = await _calendar.GetEventByIdAsync(evRes.EventId!.Value);
        Assert.NotNull(calEv);
        Assert.Equal(contactRes.CreatedEntityId, calEv!.LinkedContactPersonId);
    }

    [Fact]
    public async Task FR_SOS_02_YearlyRepeatsNextYearWhileOneTimeDoesNot()
    {
        var cRes = await _sut.SaveContactAsync(new SaveContactRequest(null, "Elif KAMA", "Eşi", null));
        var contactId = cRes.CreatedEntityId!.Value;

        await _sut.AddImportantDateAsync(new AddImportantDateRequest(contactId, "Doğum günü", new DateOnly(2026, 5, 10), ImportantDateRecurrence.Yearly, 7));
        await _sut.AddImportantDateAsync(new AddImportantDateRequest(contactId, "Tek seferlik davet", new DateOnly(2026, 5, 12), ImportantDateRecurrence.OneTime, 7));

        var nextYearOccurrences = await _sut.GetOccurrencesInRangeAsync(new DateOnly(2027, 5, 1), new DateOnly(2027, 5, 31));

        var single = Assert.Single(nextYearOccurrences);
        Assert.Equal("Doğum günü", single.Title);
        Assert.Equal(new DateOnly(2027, 5, 10), single.OccurrenceDate);
    }

    [Fact]
    public async Task FR_SOS_03_Upcoming30DaysFiltersOutFarDatesAndTriggers7DayReminder()
    {
        var cRes = await _sut.SaveContactAsync(new SaveContactRequest(null, "Ayşe KAMA", "Annesi", null));
        var today = new DateOnly(2026, 11, 23);

        await _sut.AddImportantDateAsync(new AddImportantDateRequest(cRes.CreatedEntityId!.Value, "Annemin doğum günü", today.AddDays(7), ImportantDateRecurrence.Yearly, 7));
        await _sut.AddImportantDateAsync(new AddImportantDateRequest(cRes.CreatedEntityId!.Value, "45 gün sonraki etkinlik", today.AddDays(45), ImportantDateRecurrence.OneTime, 7));

        var dash = await _sut.GetDashboardAsync(today);
        Assert.Single(dash.Upcoming30Days);
        Assert.Equal("Annemin doğum günü", dash.Upcoming30Days[0].Title);
        Assert.Single(dash.DueNotifications);
    }

    [Fact]
    public async Task FR_SOS_05_And_KT_04_SuggestsFreeSlotsExcludingBusyTimesAndCreatesFamilyEvent()
    {
        var cRes = await _sut.SaveContactAsync(new SaveContactRequest(null, "Elif KAMA", "Eşi", null));
        var anniversaryDate = new DateOnly(2026, 12, 5);
        var dateRes = await _sut.AddImportantDateAsync(new AddImportantDateRequest(cRes.CreatedEntityId!.Value, "Evlilik yıldönümü", anniversaryDate, ImportantDateRecurrence.Yearly, 7));

        // 14.00 - 16.00 aralığını doldur
        await _calendar.SaveEventAsync(new SaveCalendarEventRequest(
            null, "Öğleden sonra toplantı",
            new DateTimeOffset(2026, 12, 5, 14, 0, 0, TimeSpan.FromHours(3)),
            new DateTimeOffset(2026, 12, 5, 16, 0, 0, TimeSpan.FromHours(3)),
            EventCategory.Work, "Ofis", null));

        var slots = await _sut.SuggestFreeSlotsForImportantDateAsync(dateRes.CreatedEntityId!.Value, 90);
        Assert.DoesNotContain(slots, s => s.StartLocal.Hour == 14);
        var eveningSlot = slots.First(s => s.StartLocal.Hour == 19);

        var createRes = await _sut.CreateMeetingFromSuggestionAsync(
            dateRes.CreatedEntityId!.Value, eveningSlot.StartLocal, eveningSlot.EndLocal, "Yıldönümü Akşam Yemeği", "Ankara");

        Assert.True(createRes.IsSuccess);
        var ev = await _calendar.GetEventByIdAsync(createRes.CreatedEntityId!.Value);
        Assert.NotNull(ev);
        Assert.Equal(EventCategory.Family, ev!.Category);
    }

    [Fact]
    public async Task FR_SOS_06_And_NFR_GIZ_01_MessageDraftExcludesPrivateNotesFromExternalAi()
    {
        var cRes = await _sut.SaveContactAsync(new SaveContactRequest(null, "Deniz KAMA", "Çocuğu", "COK_OZEL_AILE_NOTU_123"));

        var draft = await _sut.GenerateMessageDraftAsync(cRes.CreatedEntityId!.Value, "Doğum günü");

        Assert.True(draft.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(draft.DraftText));
        Assert.NotNull(_fakeAi.LastRequest);
        var sentPayload = string.Join(" ", _fakeAi.LastRequest!.AllowedContextFields!.Values) + " " + _fakeAi.LastRequest.UserPrompt;
        Assert.DoesNotContain("COK_OZEL_AILE_NOTU_123", sentPayload);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private sealed class TestUser(string userId) : ICurrentUserService
    {
        public string UserId => userId;
        public bool IsAuthenticated => true;
    }

    private sealed class FakeAi : IAiAssistantService
    {
        public bool IsConfigured => true;
        public AiPromptRequest? LastRequest { get; private set; }
        public Task<AiPromptResponse> AskAsync(AiPromptRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            return Task.FromResult(new AiPromptResponse(true, "Doğum günün kutlu olsun!", ModelUsed: "fake"));
        }
    }
}
