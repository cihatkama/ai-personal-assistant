using MyLifeHub.Domain.Modules.Knowledge;

namespace MyLifeHub.Application.Modules.Knowledge;

public enum SearchMatchStatus
{
    Found = 1,
    Ambiguous = 2,
    NotFound = 3
}

public sealed record OcrExtractionResult(
    bool IsSuccess,
    string ExtractedText,
    int PageCount = 1,
    string MethodUsed = "TextLayer",
    string? ErrorMessage = null);

public interface IOcrService
{
    Task<OcrExtractionResult> ExtractTextAsync(
        byte[] fileBytes,
        string fileName,
        CancellationToken cancellationToken = default);
}

public sealed record NaturalSearchHitDto(
    Guid ArchiveItemId,
    string Title,
    ArchiveItemType ItemType,
    string CollectionName,
    string DateRangeLabel,
    string? Location,
    string? SourceFileName,
    int SourcePageNumber,
    string AnswerSnippet,
    bool HasAccessibleSource);

public sealed record NaturalSearchResponse(
    SearchMatchStatus Status,
    string Query,
    string? ResolvedPeriodLabel,
    string Message,
    NaturalSearchHitDto? PrimaryHit,
    List<NaturalSearchHitDto> CandidateHits);

public sealed record DocumentPreviewResult(
    bool IsAccessible,
    string Title,
    string DocumentTypeLabel,
    string? SourceFileName,
    int PageNumber,
    string PreviewText,
    string? ErrorMessage = null);

public sealed record CrossModuleAiResponse(
    bool IsSuccess,
    string Answer,
    List<string> GroundedSources,
    string? ErrorMessage = null);

public sealed record SaveArchiveItemRequest(
    Guid? Id,
    string Title,
    ArchiveItemType ItemType,
    string CollectionName,
    DateOnly? EventStartDate,
    DateOnly? EventEndDate,
    string? Location,
    string? RelatedPeople,
    string? ContentSummary,
    string? SourceUrl,
    Guid? LinkedCalendarEventId,
    Guid? LinkedContactPersonId,
    bool IsFavorite,
    bool IsShareable);

public sealed record KnowledgeFilterRequest(
    string? Query = null,
    ArchiveItemType? ItemType = null,
    string? CollectionName = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    bool FavoritesOnly = false);

public sealed record KnowledgeDashboardDto(
    List<ArchiveItem> Items,
    Dictionary<string, int> CollectionCounts,
    KnowledgeFilterRequest ActiveFilter);

public sealed record KnowledgeOperationResult(
    bool IsSuccess,
    string Message,
    Guid? ArchiveItemId = null);

public interface IKnowledgeService
{
    Task<KnowledgeDashboardDto> GetDashboardAsync(
        KnowledgeFilterRequest? filter = null,
        CancellationToken cancellationToken = default);

    Task<ArchiveItem?> GetItemByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<KnowledgeOperationResult> SaveItemAsync(
        SaveArchiveItemRequest request,
        Stream? attachmentStream = null,
        string? attachmentFileName = null,
        long attachmentSizeBytes = 0,
        CancellationToken cancellationToken = default);

    Task<KnowledgeOperationResult> ToggleFavoriteAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<KnowledgeOperationResult> ToggleShareableAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<KnowledgeOperationResult> DeleteItemAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<KnowledgeOperationResult> DeleteAttachmentOnlyAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<NaturalSearchResponse> SearchNaturalLanguageAsync(
        string query,
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default);

    Task<DocumentPreviewResult> PreviewDocumentAsync(
        Guid archiveItemId,
        CancellationToken cancellationToken = default);

    Task<(Stream Stream, string ContentType, string FileName)?> DownloadAttachmentAsync(
        Guid archiveItemId,
        CancellationToken cancellationToken = default);

    Task<CrossModuleAiResponse> AskCrossModuleAssistantAsync(
        string question,
        CancellationToken cancellationToken = default);

    Task<KnowledgeOperationResult> LoadSampleDataAsync(
        CancellationToken cancellationToken = default);
}
