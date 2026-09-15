namespace BulkDataProcessingPlatform.Api.Storage;

public interface IBlobStorage
{
    Task PutAsync(string key, Stream content, CancellationToken ct);
    Task<Stream> OpenReadAsync(string key, CancellationToken ct);
    Task EnsureReadyAsync(CancellationToken ct);
}
