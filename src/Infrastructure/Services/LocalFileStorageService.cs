using Application.Contracts;
using Microsoft.Extensions.Configuration;

namespace Infrastructure.Services;

public class LocalFileStorageService(IConfiguration configuration) : IFileStorageService
{
    private const string RelativeFolder = "uploads/attachments";

    private string RootPath
    {
        get
        {
            var configuredPath = configuration["FileStorage:Path"];
            var path = string.IsNullOrWhiteSpace(configuredPath)
                ? Path.Combine("wwwroot", RelativeFolder)
                : configuredPath;
            return Path.IsPathRooted(path) ? path : Path.Combine(Directory.GetCurrentDirectory(), path);
        }
    }

    public async Task<string> SaveAsync(byte[] content, string originalFileName, CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(Path.GetFileName(originalFileName));
        if (extension.Length > 12 || (extension.Length > 0 && !extension.Skip(1).All(char.IsLetterOrDigit)))
            extension = string.Empty;

        var storedFileName = $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        Directory.CreateDirectory(RootPath);
        var fullPath = Path.Combine(RootPath, storedFileName);
        await File.WriteAllBytesAsync(fullPath, content, cancellationToken);

        return $"/uploads/attachments/{storedFileName}";
    }

    public Task DeleteAsync(string fileUrl, CancellationToken cancellationToken)
    {
        const string urlPrefix = "/uploads/attachments/";
        if (!fileUrl.StartsWith(urlPrefix, StringComparison.OrdinalIgnoreCase))
            return Task.CompletedTask;

        var fileName = Path.GetFileName(fileUrl);
        if (string.IsNullOrWhiteSpace(fileName))
            return Task.CompletedTask;

        var fullPath = Path.Combine(RootPath, fileName);
        if (File.Exists(fullPath))
            File.Delete(fullPath);

        return Task.CompletedTask;
    }
}
