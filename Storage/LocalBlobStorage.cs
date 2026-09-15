using BulkDataProcessingPlatform.Api.Options;
using Microsoft.Extensions.Options;

namespace BulkDataProcessingPlatform.Api.Storage;

public sealed class LocalBlobStorage(IOptions<StorageOptions> options, IWebHostEnvironment env) : IBlobStorage
{
    private readonly string _root = Path.GetFullPath(Path.Combine(env.ContentRootPath, options.Value.LocalPath));

    public async Task PutAsync(string key, Stream content, CancellationToken ct)
    {
        Directory.CreateDirectory(_root);
        await using var file = File.Create(SafePath(key));
        await content.CopyToAsync(file, ct);
    }

    public Task<Stream> OpenReadAsync(string key, CancellationToken ct)
    {
        var path = SafePath(key);
        if (!File.Exists(path))
            throw new FileNotFoundException("Blob not found.", key);

        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult(stream);
    }

    public Task EnsureReadyAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_root);
        return Task.CompletedTask;
    }

    private string SafePath(string key)
    {
        var path = Path.GetFullPath(Path.Combine(_root, key));
        if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Invalid blob key.");
        return path;
    }
}
