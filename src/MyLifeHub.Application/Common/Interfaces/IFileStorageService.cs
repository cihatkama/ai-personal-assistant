namespace MyLifeHub.Application.Common.Interfaces;

public sealed record FileUploadResult(
    bool IsSuccess,
    string? StoredRelativePath = null,
    string? ErrorMessage = null);

/// <summary>
/// NFR-GUV-02: İzin verilen dosya türü ve 20 MB boyut sınırı doğrulamasıyla yerel dosya depolama.
/// </summary>
public interface IFileStorageService
{
    Task<FileUploadResult> SaveAsync(
        Stream fileStream,
        string originalFileName,
        long fileSizeBytes,
        string moduleFolder,
        CancellationToken cancellationToken = default);
}
