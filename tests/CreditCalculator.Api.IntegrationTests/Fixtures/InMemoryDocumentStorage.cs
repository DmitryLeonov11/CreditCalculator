using System.Collections.Concurrent;
using CreditCalculator.Application.Abstractions;

namespace CreditCalculator.Api.IntegrationTests.Fixtures;

// S3 в интеграционных тестах недоступен: документы хранятся в памяти с той же семантикой ключей.
public sealed class InMemoryDocumentStorage : IDocumentStorageService
{
    private readonly ConcurrentDictionary<string, (string ContentType, byte[] Content)> _objects = new();

    public int Count => _objects.Count;

    public Task<string> UploadDocumentAsync(
        string applicationId,
        string fileName,
        string contentType,
        Stream fileStream,
        CancellationToken cancellationToken = default)
    {
        using var memoryStream = new MemoryStream();
        fileStream.CopyTo(memoryStream);
        var key = $"applications/{applicationId}/{Guid.NewGuid():N}/{fileName}";
        _objects[key] = (contentType, memoryStream.ToArray());
        return Task.FromResult(key);
    }

    public Task<Stream?> DownloadDocumentAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        if (!_objects.TryGetValue(storagePath, out var value))
            return Task.FromResult<Stream?>(null);

        Stream stream = new MemoryStream(value.Content);
        return Task.FromResult<Stream?>(stream);
    }

    public async Task<bool> DeleteDocumentAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        if (!_objects.TryRemove(storagePath, out _))
            return false;

        await Task.CompletedTask;
        return true;
    }
}