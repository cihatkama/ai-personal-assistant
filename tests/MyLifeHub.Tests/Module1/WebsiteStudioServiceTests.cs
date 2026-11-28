using System.IO.Compression;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Application.Modules.Website;
using MyLifeHub.Infrastructure.Storage;
using MyLifeHub.Infrastructure.Website;
using Xunit;

namespace MyLifeHub.Tests.Module1;

/// <summary>
/// Modül 1 - FR-WEB-02 .. FR-WEB-08, NFR-GIZ-01, NFR-BUT-01, NFR-AI-02 ve KT-01 otomatik testleri.
/// </summary>
public sealed class WebsiteStudioServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly FakeAiAssistantService _fakeAi;
    private readonly JsonWebsiteStudioService _sut;

    public WebsiteStudioServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "mlh-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);

        var env = new FakeWebHostEnvironment(_tempRoot);
        var cvParser = new CvParserService();
        var fileStorage = new LocalFileStorageService(env);
        var publicCvGenerator = new PublicCvDocxGenerator();
        _fakeAi = new FakeAiAssistantService();
        var profileOptions = Options.Create(new UserProfileOptions
        {
            FirstName = "Cihat",
            LastName = "KAMA",
            FullName = "Cihat KAMA",
            Initials = "CK"
        });

        _sut = new JsonWebsiteStudioService(
            env,
            cvParser,
            fileStorage,
            publicCvGenerator,
            _fakeAi,
            profileOptions);
    }

    [Fact]
    public async Task FR_WEB_04_And_KT_01_DraftIsClosedToVisitorsUntilExplicitPublish()
    {
        var liveBefore = await _sut.GetLivePublishedSiteAsync("cihat-kama");
        Assert.Null(liveBefore);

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
        // v1
        var s1 = await _sut.GetStudioStateAsync();
        var v1Title = s1.Draft.ProfessionalTitle;
        await _sut.PublishDraftAsync("Birinci yayın");

        // v2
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

        // v1'e geri dön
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
    public async Task FR_WEB_08_And_NFR_GIZ_01_VisitorAiReceivesOnlyApprovedPublicFields()
    {
        await _sut.LoadSampleCvAsync();
        await _sut.PublishDraftAsync("AI gizlilik testi");

        var answer = await _sut.AskVisitorAssistantAsync("cihat-kama", "Uzmanlık alanları neler?");

        Assert.True(answer.IsSuccess);
        Assert.NotNull(_fakeAi.LastRequest);

        var sentValues = string.Join(" ", _fakeAi.LastRequest!.AllowedContextFields!.Values);
        Assert.Contains("Cihat KAMA", sentValues);
        Assert.DoesNotContain("+90 532 000 00 00", sentValues);
        Assert.DoesNotContain("Özel Ev Adresi", sentValues);
    }

    [Fact]
    public async Task NFR_AI_02_WhenAiProviderUnavailable_ReturnsGracefulErrorAndStudioRemainsUsable()
    {
        await _sut.PublishDraftAsync("v1");
        _fakeAi.ShouldFail = true;

        var aiResult = await _sut.AskVisitorAssistantAsync("cihat-kama", "Merhaba");
        Assert.False(aiResult.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(aiResult.ErrorMessage));

        // Temel profil düzenleme çalışmaya devam etmeli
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
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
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
