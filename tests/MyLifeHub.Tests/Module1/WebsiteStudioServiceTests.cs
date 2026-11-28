using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Application.Modules.Website;
using MyLifeHub.Infrastructure.Persistence;
using MyLifeHub.Infrastructure.Storage;
using MyLifeHub.Infrastructure.Website;
using Xunit;

namespace MyLifeHub.Tests.Module1;

/// <summary>
/// Modül 1 - EF Core SQLite kalıcılık, kullanıcı izolasyonu (NFR-GUV-01), FR-WEB-02..08, NFR-GIZ-01/02, NFR-BUT-01, NFR-AI-02, KT-01 testleri.
/// </summary>
public sealed class WebsiteStudioServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly SqliteConnection _connection;
    private readonly MyLifeHubDbContext _db;
    private readonly MutableCurrentUserService _currentUser;
    private readonly FakeAiAssistantService _fakeAi;
    private readonly EfWebsiteStudioService _sut;

    public WebsiteStudioServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "mlh-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);

        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var dbOptions = new DbContextOptionsBuilder<MyLifeHubDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new MyLifeHubDbContext(dbOptions);
        _db.Database.EnsureCreated();

        var env = new FakeWebHostEnvironment(_tempRoot);
        var cvParser = new CvParserService();
        var fileStorage = new LocalFileStorageService(env);
        var publicCvGenerator = new PublicCvDocxGenerator();
        _currentUser = new MutableCurrentUserService("user-a");
        _fakeAi = new FakeAiAssistantService();
        var profileOptions = Options.Create(new UserProfileOptions
        {
            FirstName = "Cihat",
            LastName = "KAMA",
            FullName = "Cihat KAMA",
            Initials = "CK"
        });

        _sut = new EfWebsiteStudioService(
            _db,
            _currentUser,
            cvParser,
            fileStorage,
            publicCvGenerator,
            _fakeAi,
            profileOptions);
    }

    [Fact]
    public async Task FR_WEB_04_And_KT_01_DraftIsClosedToVisitorsUntilExplicitPublish()
    {
        Assert.Null(await _sut.GetLivePublishedSiteAsync("cihat-kama"));

        var publishResult = await _sut.PublishDraftAsync("İlk onaylı yayın");
        Assert.True(publishResult.IsSuccess);

        var liveAfter = await _sut.GetLivePublishedSiteAsync("cihat-kama");
        Assert.NotNull(liveAfter);
        Assert.Equal("Cihat KAMA", liveAfter!.FullName);
        Assert.Equal(1, liveAfter.VersionNumber);
    }

    [Fact]
    public async Task FR_WEB_02_UpdatingDraftTitleDoesNotAffectLiveVisitorViewUntilRepublished()
    {
        await _sut.PublishDraftAsync("v1");
        var state = await _sut.GetStudioStateAsync();
        var originalTitle = state.Draft.ProfessionalTitle;

        var updateResult = await _sut.UpdateDraftAsync(new UpdateProfileDraftRequest(
            FullName: state.Draft.FullName,
            ProfessionalTitle: "Yeni Taslak Unvanı",
            Biography: state.Draft.Biography,
            PublicSlug: state.Draft.PublicSlug,
            EducationText: "Ankara Bilim Üniversitesi | Bilgisayar Mühendisliği | 2024 - 2026",
            ExperiencesText: "Baş Mimar | Kurum | 2024 - Günümüz | Özet",
            SkillsText: "C#, .NET 10",
            ShowEmail: true,
            PublicEmail: "cihat@ornek.org",
            ShowLinkedIn: true,
            LinkedInUrl: "https://linkedin.com/in/cihat-kama",
            ShowCity: true,
            City: "Ankara",
            IncludePublicCvDownload: true));

        Assert.True(updateResult.IsSuccess);

        var updatedState = await _sut.GetStudioStateAsync();
        var live = await _sut.GetLivePublishedSiteAsync("cihat-kama");

        Assert.Equal("Yeni Taslak Unvanı", updatedState.Draft.ProfessionalTitle);
        Assert.Equal(originalTitle, live!.ProfessionalTitle);
    }

    [Fact]
    public async Task FR_WEB_02_EditSelectedWork_UpdatesExistingWorkItem()
    {
        var state = await _sut.GetStudioStateAsync();
        var firstWork = state.Draft.SelectedWorks.First();

        var editResult = await _sut.EditSelectedWorkAsync(new EditSelectedWorkRequest(
            firstWork.Id,
            "Güncellenmiş Çalışma Başlığı",
            "Güncellenmiş özet",
            "Konuşma",
            "Aralık 2026"));

        Assert.True(editResult.IsSuccess);
        var after = await _sut.GetStudioStateAsync();
        var updated = after.Draft.SelectedWorks.First(w => w.Id == firstWork.Id);
        Assert.Equal("Güncellenmiş Çalışma Başlığı", updated.Title);
        Assert.Equal("Aralık 2026", updated.DateLabel);
    }

    [Fact]
    public async Task FR_WEB_03_ShareableRecordGeneratesProposalWithSourceAndAppliesToDraft()
    {
        var state = await _sut.GetStudioStateAsync();
        var kamuVerisi = state.ShareableRecords.FirstOrDefault(r => r.Title.Contains("Kamu Verisi"));

        Assert.NotNull(kamuVerisi);
        Assert.True(kamuVerisi!.IsShareable);
        Assert.False(string.IsNullOrWhiteSpace(kamuVerisi.SuggestedHeadline));
        Assert.False(string.IsNullOrWhiteSpace(kamuVerisi.SuggestedSummary));
        Assert.False(string.IsNullOrWhiteSpace(kamuVerisi.SourceLink));

        var applyResult = await _sut.ApplyShareableRecordToDraftAsync(
            kamuVerisi.Id,
            "Kamu Verisi Çalıştayı — Onaylı Özet",
            "Açık veri ve performans izleme sunumu.");

        Assert.True(applyResult.IsSuccess);

        var afterState = await _sut.GetStudioStateAsync();
        Assert.Contains(afterState.Draft.SelectedWorks, w => w.Title == "Kamu Verisi Çalıştayı — Onaylı Özet");
    }

    [Fact]
    public async Task FR_WEB_05_And_NFR_GIZ_02_ImportCvHidesEmailDeletesPreviousFileAndAllowsDeletion()
    {
        using var cv1 = CreateMiniDocx(["Cihat KAMA", "Mimar", "E-posta: ozel@ornek.org", "Telefon: +90 532 999 88 77"]);
        var r1 = await _sut.ImportCvAsync(cv1, "cv1.docx", cv1.Length);
        Assert.True(r1.IsSuccess);

        var state1 = await _sut.GetStudioStateAsync();
        Assert.False(state1.Draft.Contact.ShowEmail); // Ö3: CV'den gelen e-posta varsayılan olarak gizli
        var firstFilePath = Path.Combine(_tempRoot, "App_Data", "uploads", state1.Draft.SourceCvStoredPath!);
        Assert.True(File.Exists(firstFilePath));

        // İkinci CV yüklenince ilk CV dosyası diskten silinmeli (K4 / NFR-GIZ-02)
        using var cv2 = CreateMiniDocx(["Cihat KAMA", "Baş Mimar"]);
        var r2 = await _sut.ImportCvAsync(cv2, "cv2.docx", cv2.Length);
        Assert.True(r2.IsSuccess);
        Assert.False(File.Exists(firstFilePath));

        // Kaynak CV silme işlemi ikinci dosyayı da temizlemeli
        var state2 = await _sut.GetStudioStateAsync();
        var secondFilePath = Path.Combine(_tempRoot, "App_Data", "uploads", state2.Draft.SourceCvStoredPath!);
        Assert.True(File.Exists(secondFilePath));

        var delResult = await _sut.DeleteSourceCvAsync();
        Assert.True(delResult.IsSuccess);
        Assert.False(File.Exists(secondFilePath));
    }

    [Fact]
    public async Task FR_WEB_05_PublicCvDownloadExcludesPrivatePhoneAndHomeAddress()
    {
        await _sut.LoadSampleCvAsync();
        await _sut.PublishDraftAsync("Genel CV testi");

        var cvFile = await _sut.DownloadLivePublicCvAsync("cihat-kama");
        Assert.NotNull(cvFile);
        Assert.EndsWith(".docx", cvFile!.FileName);

        using var ms = new MemoryStream(cvFile.Content);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        using var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
        var documentXml = await reader.ReadToEndAsync();

        Assert.Contains("Cihat KAMA", documentXml);
        Assert.DoesNotContain("+90 532 000 00 00", documentXml);
        Assert.DoesNotContain("Özel Ev Adresi", documentXml);
    }

    [Fact]
    public async Task FR_WEB_06_UnpublishClosesVisitorPageAndPublicCvDownload()
    {
        await _sut.PublishDraftAsync("v1");
        Assert.NotNull(await _sut.GetLivePublishedSiteAsync("cihat-kama"));
        Assert.NotNull(await _sut.DownloadLivePublicCvAsync("cihat-kama"));

        var unpublishResult = await _sut.UnpublishSiteAsync();
        Assert.True(unpublishResult.IsSuccess);

        Assert.Null(await _sut.GetLivePublishedSiteAsync("cihat-kama"));
        Assert.Null(await _sut.DownloadLivePublicCvAsync("cihat-kama"));
    }

    [Fact]
    public async Task FR_WEB_07_RepublishingFirstVersionAfterTwoPublishesRestoresFirstContent()
    {
        var s1 = await _sut.GetStudioStateAsync();
        var v1Title = s1.Draft.ProfessionalTitle;
        await _sut.PublishDraftAsync("Birinci yayın");

        await _sut.UpdateDraftAsync(new UpdateProfileDraftRequest(
            FullName: s1.Draft.FullName,
            ProfessionalTitle: "İkinci Sürüm Unvanı",
            Biography: s1.Draft.Biography,
            PublicSlug: s1.Draft.PublicSlug,
            EducationText: string.Empty,
            ExperiencesText: string.Empty,
            SkillsText: "C#",
            ShowEmail: true,
            PublicEmail: "cihat@ornek.org",
            ShowLinkedIn: false,
            LinkedInUrl: string.Empty,
            ShowCity: true,
            City: "Ankara",
            IncludePublicCvDownload: true));
        await _sut.PublishDraftAsync("İkinci yayın");

        var liveV2 = await _sut.GetLivePublishedSiteAsync("cihat-kama");
        Assert.Equal(2, liveV2!.VersionNumber);
        Assert.Equal("İkinci Sürüm Unvanı", liveV2.ProfessionalTitle);

        var rollback = await _sut.RepublishVersionAsync(1);
        Assert.True(rollback.IsSuccess);

        var liveRestored = await _sut.GetLivePublishedSiteAsync("cihat-kama");
        Assert.Equal(1, liveRestored!.VersionNumber);
        Assert.Equal(v1Title, liveRestored.ProfessionalTitle);
    }

    [Fact]
    public async Task NFR_BUT_01_DuplicatePublishWithSameContentDoesNotCreateDuplicateVersion()
    {
        await _sut.PublishDraftAsync("İlk yayın");
        await _sut.PublishDraftAsync("Aynı içerik tekrar");

        var state = await _sut.GetStudioStateAsync();
        Assert.Single(state.PublishedVersions);
    }

    [Fact]
    public async Task FR_WEB_08_And_NFR_GIZ_01_VisitorAiRespectsUserConsentAndExcludesPrivateData()
    {
        await _sut.LoadSampleCvAsync();
        var s = await _sut.GetStudioStateAsync();
        // Kullanıcı biyografi paylaşımını kapattı, yetkinlikleri açık bıraktı (Ö1)
        await _sut.UpdateDraftAsync(new UpdateProfileDraftRequest(
            FullName: s.Draft.FullName,
            ProfessionalTitle: s.Draft.ProfessionalTitle,
            Biography: "GIZLI_BIYOGRAFI_METNI",
            PublicSlug: s.Draft.PublicSlug,
            EducationText: string.Empty,
            ExperiencesText: string.Empty,
            SkillsText: "C#, .NET 10",
            ShowEmail: true,
            PublicEmail: "cihat@ornek.org",
            ShowLinkedIn: false,
            LinkedInUrl: string.Empty,
            ShowCity: true,
            City: "Ankara",
            IncludePublicCvDownload: true,
            ShareBiography: false,
            ShareSkills: true));
        await _sut.PublishDraftAsync("AI onay testi");

        var answer = await _sut.AskVisitorAssistantAsync("cihat-kama", "Uzmanlık alanları neler?");

        Assert.True(answer.IsSuccess);
        Assert.NotNull(_fakeAi.LastRequest);

        var sentValues = string.Join(" ", _fakeAi.LastRequest!.AllowedContextFields!.Values);
        Assert.Contains("C#", sentValues);
        Assert.DoesNotContain("GIZLI_BIYOGRAFI_METNI", sentValues);
        Assert.DoesNotContain("+90 532 000 00 00", sentValues);
        Assert.DoesNotContain("Özel Ev Adresi", sentValues);
    }

    [Fact]
    public async Task NFR_GUV_01_MultiUserOwnershipIsolation_SeparatesStudiosPerUser()
    {
        // User A özel başlıkla kaydeder
        _currentUser.SetUser("user-a");
        var stateA = await _sut.GetStudioStateAsync();
        await _sut.UpdateDraftAsync(new UpdateProfileDraftRequest(
            "Kullanıcı A", "A Unvanı", "A Biyo", "kullanici-a",
            "", "", "C#", false, "", false, "", false, "", false));

        // User B kendi izole stüdyosunu görür; User A'nın verisine ulaşamaz
        _currentUser.SetUser("user-b");
        var stateB = await _sut.GetStudioStateAsync();
        Assert.NotEqual("Kullanıcı A", stateB.Draft.FullName);
        Assert.Equal("user-b", stateB.OwnerUserId);
    }

    [Fact]
    public async Task NFR_AI_02_WhenAiProviderUnavailable_ReturnsGracefulErrorAndStudioRemainsUsable()
    {
        await _sut.PublishDraftAsync("v1");
        _fakeAi.ShouldFail = true;

        var aiResult = await _sut.AskVisitorAssistantAsync("cihat-kama", "Merhaba");
        Assert.False(aiResult.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(aiResult.ErrorMessage));

        var state = await _sut.GetStudioStateAsync();
        var editResult = await _sut.UpdateDraftAsync(new UpdateProfileDraftRequest(
            FullName: state.Draft.FullName,
            ProfessionalTitle: "AI Kapalıyken Güncellenen Unvan",
            Biography: state.Draft.Biography,
            PublicSlug: state.Draft.PublicSlug,
            EducationText: string.Empty,
            ExperiencesText: string.Empty,
            SkillsText: "C#",
            ShowEmail: true,
            PublicEmail: "cihat@ornek.org",
            ShowLinkedIn: false,
            LinkedInUrl: string.Empty,
            ShowCity: true,
            City: "Ankara",
            IncludePublicCvDownload: true));

        Assert.True(editResult.IsSuccess);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private static MemoryStream CreateMiniDocx(string[] lines)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var doc = new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(w + "document",
                new XAttribute(XNamespace.Xmlns + "w", w),
                new XElement(w + "body",
                    lines.Select(p => new XElement(w + "p", new XElement(w + "r", new XElement(w + "t", p)))))));

        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("word/document.xml");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(doc.ToString(SaveOptions.DisableFormatting));
        }
        ms.Position = 0;
        return ms;
    }

    private sealed class MutableCurrentUserService(string initialUserId) : ICurrentUserService
    {
        public string UserId { get; private set; } = initialUserId;
        public bool IsAuthenticated => true;
        public void SetUser(string userId) => UserId = userId;
    }

    private sealed class FakeAiAssistantService : IAiAssistantService
    {
        public bool IsConfigured => !ShouldFail;
        public bool ShouldFail { get; set; }
        public AiPromptRequest? LastRequest { get; private set; }

        public Task<AiPromptResponse> AskAsync(AiPromptRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            if (ShouldFail)
            {
                return Task.FromResult(new AiPromptResponse(false, string.Empty, "Yapay zekâ servisine erişilemiyor."));
            }

            return Task.FromResult(new AiPromptResponse(true, "Onaylı profil verilerine göre örnek yanıt.", ModelUsed: "fake-gemini"));
        }
    }

    private sealed class FakeWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "MyLifeHub.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = contentRootPath;
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
