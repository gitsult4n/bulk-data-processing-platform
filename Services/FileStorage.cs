namespace BulkDataProcessingPlatform.Api.Services;

public sealed class FileStorage(IConfiguration configuration, IWebHostEnvironment env)
{
    private readonly string _root = Directory.CreateDirectory(
        Path.Combine(env.ContentRootPath, configuration["Storage:LocalPath"] ?? "uploads")).FullName;

    public async Task SaveAsync(string key, Stream content, CancellationToken ct)
    {
        await using var file = File.Create(Path.Combine(_root, key));
        await content.CopyToAsync(file, ct);
    }

    public Stream OpenRead(string key) =>
        new FileStream(Path.Combine(_root, key), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
}
