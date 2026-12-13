using Application.Contracts;

namespace Web.Services;

public class LocalFileStorageService(IWebHostEnvironment environment, IConfiguration configuration) : IFileStorageService
{
    private const string RelativeFolder = "uploads/attachments";

    private string RootPath
    {
        get
        {
            var configuredPath = configuration["FileStorage:Path"];
            if (!string.IsNullOrWhiteSpace(configuredPath))
                return Path.IsPathRooted(configuredPath)
                    ? configuredPath
                    : Path.Combine(environment.ContentRootPath, configuredPath);

            var webRoot = environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot");
            return Path.Combine(webRoot, "uploads", "attachments");
        }
    }

    public async Task<string> SaveAsync(byte[] content, string originalFileName, CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(Path.GetFileName(originalFileName));
        if (extension.Length > 12 || (extension.Length > 0 && !extension.Skip(1).All(char.IsLetterOrDigit)))
            extension = string.Empty;

        var storedFileName = $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        Directory.CreateDirectory(RootPath);
        await File.WriteAllBytesAsync(Path.Combine(RootPath, storedFileName), content, cancellationToken);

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
