namespace BulkDataProcessingPlatform.Api.Processing;

public sealed class CsvRowReader(Stream stream) : IRowReader
{
    private readonly StreamReader _reader = new(stream);

    public async ValueTask<RawRow?> ReadAsync(CancellationToken ct)
    {
        var line = await _reader.ReadLineAsync(ct);
        return line is null ? null : new RawRow(line.Split(','), line);
    }

    public void Dispose() => _reader.Dispose();
}
