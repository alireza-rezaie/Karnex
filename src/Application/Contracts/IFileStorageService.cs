namespace Application.Contracts;

public interface IFileStorageService
{
    Task<string> SaveAsync(byte[] content, string originalFileName, CancellationToken cancellationToken);
    Task DeleteAsync(string fileUrl, CancellationToken cancellationToken);
}
