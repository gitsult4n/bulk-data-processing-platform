namespace BulkDataProcessingPlatform.Api.Processing;

public interface IRowReader : IDisposable
{
    ValueTask<RawRow?> ReadAsync(CancellationToken ct);
}
