namespace MyLifeHub.Application.Common.Interfaces;

public sealed record FileUploadResult(
    bool IsSuccess,
    string? StoredRelativePath = null,
    string? ErrorMessage = null);

/// <summary>
/// NFR-GUV-02 & NFR-GIZ-02: İzin verilen dosya türü, 20 MB boyut sınırı ve güvenli silme/okuma ile yerel dosya depolama.
/// </summary>
public interface IFileStorageService
{
    Task<FileUploadResult> SaveAsync(
        Stream fileStream,
        string originalFileName,
        long fileSizeBytes,
        string moduleFolder,
        CancellationToken cancellationToken = default);

    Task<Stream?> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default);

    Task DeleteAsync(string? relativePath, CancellationToken cancellationToken = default);
}
