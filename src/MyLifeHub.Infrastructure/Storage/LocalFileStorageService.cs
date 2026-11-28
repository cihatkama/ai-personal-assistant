using Microsoft.AspNetCore.Hosting;
using MyLifeHub.Application.Common.Interfaces;

namespace MyLifeHub.Infrastructure.Storage;

public sealed class LocalFileStorageService : IFileStorageService
{
    private const long MaxFileSizeBytes = 20L * 1024 * 1024; // NFR-GUV-02: 20 MB

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".docx", ".csv", ".xlsx", ".png", ".jpg", ".jpeg", ".txt"
    };

    private readonly string _rootStoragePath;

    public LocalFileStorageService(IWebHostEnvironment environment)
    {
        _rootStoragePath = Path.Combine(environment.ContentRootPath, "App_Data", "uploads");
    }

    public async Task<FileUploadResult> SaveAsync(
        Stream fileStream,
        string originalFileName,
        long fileSizeBytes,
        string moduleFolder,
        CancellationToken cancellationToken = default)
    {
        if (fileSizeBytes <= 0 || fileSizeBytes > MaxFileSizeBytes)
        {
            return new FileUploadResult(false, ErrorMessage: "Dosya boyutu 0 ile 20 MB arasında olmalıdır.");
        }

        var extension = Path.GetExtension(originalFileName);
        if (string.IsNullOrWhiteSpace(extension) || !AllowedExtensions.Contains(extension))
        {
            return new FileUploadResult(false, ErrorMessage: $"İzin verilmeyen dosya türü: {extension}");
        }

        var safeModule = Path.GetFileName(moduleFolder);
        var targetDirectory = Path.Combine(_rootStoragePath, safeModule);
        Directory.CreateDirectory(targetDirectory);

        var storedFileName = $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        var fullPath = Path.Combine(targetDirectory, storedFileName);

        await using var output = File.Create(fullPath);
        await fileStream.CopyToAsync(output, cancellationToken);

        return new FileUploadResult(true, Path.Combine(safeModule, storedFileName));
    }
}
