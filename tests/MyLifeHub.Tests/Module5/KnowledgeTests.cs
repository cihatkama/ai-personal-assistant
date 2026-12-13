using System.Buffers.Binary;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Modules.Knowledge;
using MyLifeHub.Domain.Modules.Calendar;
using MyLifeHub.Domain.Modules.Knowledge;
using MyLifeHub.Infrastructure.AI;
using MyLifeHub.Infrastructure.Knowledge;
using MyLifeHub.Infrastructure.Persistence;
using MyLifeHub.Infrastructure.Storage;
using Xunit;

namespace MyLifeHub.Tests.Module5;

/// <summary>
/// Modül 5 (FR-BIL-01 .. FR-BIL-09, NFR-AI-01, NFR-GIZ-02, KT-05) otomatik testleri.
/// </summary>
public sealed class KnowledgeTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly SqliteConnection _connection;
    private readonly MyLifeHubDbContext _db;
    private readonly TestUser _user = new("know-user-1");
    private readonly FakeAi _fakeAi = new();
    private readonly LocalFileStorageService _storage;
    private readonly EfKnowledgeService _sut;

    public KnowledgeTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "mlh-know-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);

        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<MyLifeHubDbContext>().UseSqlite(_connection).Options;
        _db = new MyLifeHubDbContext(options);
        _db.Database.EnsureCreated();

        var env = new FakeEnv(_tempRoot);
        _storage = new LocalFileStorageService(env);
        var ocr = new LocalOcrService(new DummyHttpClientFactory(), Options.Create(new GeminiOptions()), NullLogger<LocalOcrService>.Instance);
        _sut = new EfKnowledgeService(_db, _user, _storage, ocr, _fakeAi);
    }

    [Fact]
    public async Task FR_BIL_01_And_NFR_GIZ_02_DeletedItemAndAttachmentRemovedFromSearchAndDisk()
    {
        var docBytes = Encoding.UTF8.GetBytes("Rezervasyon no: 98765 Mavi Zeytin Butik Otel");
        using var stream = new MemoryStream(docBytes);

        var save = await _sut.SaveItemAsync(
            new SaveArchiveItemRequest(null, "Silinecek Tatil", ArchiveItemType.Activity, "Seyahatler",
                new DateOnly(2026, 7, 10), new DateOnly(2026, 7, 15), "Bodrum", null, "Test özeti", null, null, null, false, false),
            stream, "rezervasyon.txt", docBytes.Length);

        Assert.True(save.IsSuccess);
        var storedItem = await _sut.GetItemByIdAsync(save.ArchiveItemId!.Value);
        var fullFilePath = Path.Combine(_tempRoot, "App_Data", "uploads", storedItem!.SourceStoredPath!);
        Assert.True(File.Exists(fullFilePath));

        await _sut.DeleteItemAsync(storedItem.Id);

        Assert.False(File.Exists(fullFilePath));
        var searchAfter = await _sut.SearchNaturalLanguageAsync("Silinecek Tatil Bodrum");
        Assert.Equal(SearchMatchStatus.NotFound, searchAfter.Status);
    }

    [Fact]
    public async Task FR_BIL_03_FiltersByTypeAndDateAndPersistsFavorite()
    {
        var r1 = await _sut.SaveItemAsync(new SaveArchiveItemRequest(
            null, "Datça Tatili", ArchiveItemType.Activity, "Seyahatler",
            new DateOnly(2026, 7, 18), new DateOnly(2026, 7, 23), "Datça", null, "Otel", null, null, null, true, false));
        await _sut.SaveItemAsync(new SaveArchiveItemRequest(
            null, "Vergi Belgesi", ArchiveItemType.Document, "Genel",
            new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 1), "Ankara", null, "Belge", null, null, null, false, false));

        var dash = await _sut.GetDashboardAsync(new KnowledgeFilterRequest(
            ItemType: ArchiveItemType.Activity,
            FromDate: new DateOnly(2026, 7, 1),
            ToDate: new DateOnly(2026, 7, 31),
            FavoritesOnly: true));

        var single = Assert.Single(dash.Items);
        Assert.Equal(r1.ArchiveItemId, single.Id);
        Assert.True(single.IsFavorite);
    }

    [Fact]
    public async Task FR_BIL_04_05_And_KT_05_LastSummerQueryOnNov22Finds2026DatcaAndExcludes2025()
    {
        var docBytes = Encoding.UTF8.GetBytes("Rezervasyon: Mavi Zeytin Butik Otel, Datça, 18-23 Temmuz 2026");
        using var stream = new MemoryStream(docBytes);

        await _sut.SaveItemAsync(
            new SaveArchiveItemRequest(null, "Datça aile tatili", ArchiveItemType.Activity, "Seyahatler",
                new DateOnly(2026, 7, 18), new DateOnly(2026, 7, 23), "Datça, Muğla", "Aile",
                "Mavi Zeytin Butik Otel konaklaması", null, null, null, true, false),
            stream, "Datca_rezervasyon_onayi.txt", docBytes.Length);

        await _sut.SaveItemAsync(new SaveArchiveItemRequest(
            null, "2025 Çeşme tatili", ArchiveItemType.Activity, "Seyahatler",
            new DateOnly(2025, 7, 10), new DateOnly(2025, 7, 15), "Çeşme", null,
            "Eski Yaz Oteli konaklaması", null, null, null, false, false));

        var result = await _sut.SearchNaturalLanguageAsync(
            "Geçen yaz gittiğim otelin adı neydi?",
            new DateOnly(2026, 11, 22));

        Assert.Equal(SearchMatchStatus.Found, result.Status);
        Assert.NotNull(result.PrimaryHit);
        Assert.Contains("Mavi Zeytin Butik Otel", result.PrimaryHit!.AnswerSnippet);
        Assert.Equal("Datca_rezervasyon_onayi.txt", result.PrimaryHit.SourceFileName);
    }

    [Fact]
    public async Task FR_BIL_06_MultipleMatchesReturnAmbiguousOptions_AndEmptyReturnsNotFound()
    {
        // Boş arşiv -> NotFound
        var emptyRes = await _sut.SearchNaturalLanguageAsync("Geçen yaz gittiğim otelin adı neydi?", new DateOnly(2026, 11, 22));
        Assert.Equal(SearchMatchStatus.NotFound, emptyRes.Status);

        // İki uygun 2026 yaz tatili (Datça + Kaş) -> Ambiguous
        await _sut.SaveItemAsync(new SaveArchiveItemRequest(
            null, "Datça aile tatili", ArchiveItemType.Activity, "Seyahatler",
            new DateOnly(2026, 7, 18), new DateOnly(2026, 7, 23), "Datça", null,
            "Mavi Zeytin Butik Otel", null, null, null, false, false));
        await _sut.SaveItemAsync(new SaveArchiveItemRequest(
            null, "Kaş tatili", ArchiveItemType.Activity, "Seyahatler",
            new DateOnly(2026, 8, 5), new DateOnly(2026, 8, 9), "Kaş", null,
            "Akdeniz Taş Otel", null, null, null, false, false));

        var multiRes = await _sut.SearchNaturalLanguageAsync("Geçen yaz gittiğim otelin adı neydi?", new DateOnly(2026, 11, 22));
        Assert.Equal(SearchMatchStatus.Ambiguous, multiRes.Status);
        Assert.Null(multiRes.PrimaryHit);
        Assert.Equal(2, multiRes.CandidateHits.Count);
    }

    [Fact]
    public async Task FR_BIL_07_PreviewShowsPageAndReportsErrorWhenAttachmentDeleted()
    {
        var bytes = Encoding.UTF8.GetBytes("Sayfa 1: Mavi Zeytin Butik Otel Onayı");
        using var stream = new MemoryStream(bytes);

        var save = await _sut.SaveItemAsync(
            new SaveArchiveItemRequest(null, "Datça tatili", ArchiveItemType.Activity, "Seyahatler",
                new DateOnly(2026, 7, 18), new DateOnly(2026, 7, 23), "Datça", null, "Otel", null, null, null, false, false),
            stream, "onay.txt", bytes.Length);

        var previewOk = await _sut.PreviewDocumentAsync(save.ArchiveItemId!.Value);
        Assert.True(previewOk.IsAccessible);
        Assert.Equal(1, previewOk.PageNumber);
        Assert.Contains("Mavi Zeytin Butik Otel", previewOk.PreviewText);

        await _sut.DeleteAttachmentOnlyAsync(save.ArchiveItemId.Value);

        var previewDeleted = await _sut.PreviewDocumentAsync(save.ArchiveItemId.Value);
        Assert.False(previewDeleted.IsAccessible);
        Assert.Contains("silinmiş", previewDeleted.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FR_BIL_08_ScannedPngImageOcrIndexesHotelNameForSearch()
    {
        var pngBytes = CreateMinimalPngWithTextChunk("Rezervasyon Onayi: Mavi Zeytin Butik Otel Datca");
        using var ms = new MemoryStream(pngBytes);

        var save = await _sut.SaveItemAsync(
            new SaveArchiveItemRequest(null, "Taranmış Tatil Fişi", ArchiveItemType.Document, "Seyahatler",
                new DateOnly(2026, 7, 18), new DateOnly(2026, 7, 23), "Datça", null, null, null, null, null, false, false),
            ms, "taranmis-rezervasyon.png", pngBytes.Length);

        Assert.True(save.IsSuccess);
        var search = await _sut.SearchNaturalLanguageAsync("Mavi Zeytin");
        Assert.Equal(SearchMatchStatus.Found, search.Status);
        Assert.Equal(save.ArchiveItemId, search.PrimaryHit!.ArchiveItemId);
    }

    [Fact]
    public async Task FR_BIL_09_And_NFR_AI_01_CrossModuleQueryAnd20QueryEvaluationSuiteMeets90Percent()
    {
        await _sut.LoadSampleDataAsync();
        _db.CalendarEvents.Add(new CalendarEvent
        {
            OwnerUserId = _user.UserId,
            Title = "Kamu Verisi Çalıştayı",
            StartAt = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.FromHours(3)).ToUniversalTime(),
            EndAt = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.FromHours(3)).ToUniversalTime(),
            Category = EventCategory.Work,
            Location = "Ankara"
        });
        await _db.SaveChangesAsync();

        var cross = await _sut.AskCrossModuleAssistantAsync("Yaklaşan çalışma ve Datça tatilim arasındaki bağlantılar neler?");
        Assert.True(cross.IsSuccess);
        Assert.NotEmpty(cross.GroundedSources);

        // NFR-AI-01: 20 soruluk test setinde en az 18 (%90) doğru davranış ve dayanak kaynak
        var queries = new (string Query, SearchMatchStatus Expected)[]
        {
            ("Geçen yaz gittiğim otelin adı neydi?", SearchMatchStatus.Found),
            ("Datça tatili neredeydi?", SearchMatchStatus.Found),
            ("Mavi Zeytin Butik Otel", SearchMatchStatus.Found),
            ("2025'teki kamu verisi sunumum nerede?", SearchMatchStatus.Found),
            ("Deniz'in okul gösterisi ne zamandı?", SearchMatchStatus.Found),
            ("Beypazarı hafta sonu gezisi", SearchMatchStatus.Found),
            ("Kamu Verisi Sunumu", SearchMatchStatus.Found),
            ("Elif KAMA Datça", SearchMatchStatus.Found),
            ("2026 Beypazarı", SearchMatchStatus.Found),
            ("Ankara sunum", SearchMatchStatus.Found),
            ("Muğla tatili", SearchMatchStatus.Found),
            ("Geçen yaz Datça", SearchMatchStatus.Found),
            ("Kariyer koleksiyonu sunum", SearchMatchStatus.Found),
            ("Aile gösteri Deniz", SearchMatchStatus.Found),
            ("Seyahatler Beypazarı", SearchMatchStatus.Found),
            ("Uzay mekiği bileti nerede?", SearchMatchStatus.NotFound),
            ("2019 Tokyo maratonu", SearchMatchStatus.NotFound),
            ("Var olmayan kayıt xyz999", SearchMatchStatus.NotFound),
            ("Geçen yıl Muğla", SearchMatchStatus.NotFound),
            ("Geçen yaz", SearchMatchStatus.Found)
        };

        var passed = 0;
        var refDate = new DateOnly(2026, 11, 22);
        foreach (var (q, expected) in queries)
        {
            var res = await _sut.SearchNaturalLanguageAsync(q, refDate);
            var hasGroundedSourceIfFound = res.Status != SearchMatchStatus.Found || res.PrimaryHit is not null;
            if (res.Status == expected && hasGroundedSourceIfFound)
            {
                passed++;
            }
        }

        Assert.True(passed >= 18, $"NFR-AI-01 hedefi 18/20 idi, ancak {passed}/20 geçti.");
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
        if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true);
    }

    private static byte[] CreateMinimalPngWithTextChunk(string text)
    {
        using var ms = new MemoryStream();
        // PNG signature
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        // tEXt chunk: "OCR\0<text>"
        var payload = Encoding.Latin1.GetBytes("OCR\0" + text);
        WriteChunk(ms, "tEXt", payload);
        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WriteChunk(MemoryStream ms, string type, byte[] data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        ms.Write(lenBytes);
        ms.Write(Encoding.ASCII.GetBytes(type));
        ms.Write(data);
        ms.Write(new byte[4]); // dummy CRC
    }

    private sealed class TestUser(string userId) : ICurrentUserService
    {
        public string UserId => userId;
        public bool IsAuthenticated => true;
    }

    private sealed class FakeAi : IAiAssistantService
    {
        public bool IsConfigured => true;
        public Task<AiPromptResponse> AskAsync(AiPromptRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AiPromptResponse(true, "Çapraz modül yanıtı.", ModelUsed: "fake"));
    }

    private sealed class DummyHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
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
