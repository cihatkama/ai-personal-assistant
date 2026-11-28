using MyLifeHub.Domain.Modules.Website;

namespace MyLifeHub.Application.Modules.Website;

public sealed record CvParseResult(
    bool IsSuccess,
    string? FullName = null,
    string? ProfessionalTitle = null,
    string? Biography = null,
    List<EducationEntry>? Education = null,
    List<ExperienceEntry>? Experiences = null,
    List<string>? Skills = null,
    string? DetectedEmail = null,
    string? DetectedPrivatePhone = null,
    string? DetectedPrivateAddress = null,
    string? ErrorMessage = null);

public interface ICvParserService
{
    Task<CvParseResult> ParseAsync(
        Stream fileStream,
        string fileName,
        long fileSizeBytes,
        CancellationToken cancellationToken = default);
}

public sealed record PublicCvFileResult(
    byte[] Content,
    string ContentType,
    string FileName);

public interface IPublicCvGenerator
{
    PublicCvFileResult GeneratePublicCv(PublishedSiteVersion publishedVersion);
}

public sealed record UpdateProfileDraftRequest(
    string FullName,
    string ProfessionalTitle,
    string Biography,
    string PublicSlug,
    string EducationText,
    string ExperiencesText,
    string SkillsText,
    bool ShowEmail,
    string PublicEmail,
    bool ShowLinkedIn,
    string LinkedInUrl,
    bool ShowCity,
    string City,
    bool IncludePublicCvDownload,
    bool ShareBiography = true,
    bool ShareExperiences = true,
    bool ShareEducation = true,
    bool ShareSkills = true,
    bool ShareSelectedWorks = true,
    bool SharePublicContact = true);

public sealed record AddSelectedWorkRequest(
    string Title,
    string Summary,
    string Category,
    string DateLabel,
    string? SourceReference,
    string? SourceUrl);

public sealed record EditSelectedWorkRequest(
    Guid WorkId,
    string Title,
    string Summary,
    string Category,
    string DateLabel);

public sealed record CreateShareableRecordRequest(
    string Title,
    string RecordType,
    string DateLabel,
    string Description,
    string? SourceLink);

public sealed record WebsiteOperationResult(
    bool IsSuccess,
    string Message);

public sealed record VisitorAiAnswerResult(
    bool IsSuccess,
    string Content,
    string? ErrorMessage = null,
    string? ModelUsed = null);

public sealed record SourceCvDownloadResult(
    Stream ContentStream,
    string ContentType,
    string FileName);

public interface IWebsiteStudioService
{
    Task<WebsiteStudioState> GetStudioStateAsync(CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> UpdateDraftAsync(UpdateProfileDraftRequest request, CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> ImportCvAsync(Stream fileStream, string fileName, long fileSizeBytes, CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> DeleteSourceCvAsync(CancellationToken cancellationToken = default);
    Task<SourceCvDownloadResult?> OpenSourceCvAsync(CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> LoadSampleCvAsync(CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> ToggleShareableRecordAsync(Guid recordId, bool isShareable, CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> ApplyShareableRecordToDraftAsync(Guid recordId, string? customTitle, string? customSummary, CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> AddShareableRecordAsync(CreateShareableRecordRequest request, CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> AddSelectedWorkAsync(AddSelectedWorkRequest request, CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> EditSelectedWorkAsync(EditSelectedWorkRequest request, CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> ToggleSelectedWorkAsync(Guid workId, bool isIncluded, CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> RemoveSelectedWorkAsync(Guid workId, CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> PublishDraftAsync(string? changeNote, CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> UnpublishSiteAsync(CancellationToken cancellationToken = default);
    Task<WebsiteOperationResult> RepublishVersionAsync(int versionNumber, CancellationToken cancellationToken = default);
    Task<PublishedSiteVersion?> GetPublishedVersionAsync(int versionNumber, CancellationToken cancellationToken = default);
    Task<PublishedSiteVersion?> GetLivePublishedSiteAsync(string? slug = null, CancellationToken cancellationToken = default);
    Task<PublicCvFileResult?> DownloadLivePublicCvAsync(string? slug = null, CancellationToken cancellationToken = default);
    Task<VisitorAiAnswerResult> AskVisitorAssistantAsync(string slug, string question, CancellationToken cancellationToken = default);
    Task<VisitorAiAnswerResult> GetStudioImprovementSuggestionsAsync(CancellationToken cancellationToken = default);
}
