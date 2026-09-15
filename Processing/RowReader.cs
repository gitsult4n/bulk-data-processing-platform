namespace BulkDataProcessingPlatform.Api.Processing;

internal readonly record struct RawRow(string[] Cells, string Raw)
{
    public bool IsBlank => Cells.All(string.IsNullOrWhiteSpace);
}

internal interface IRowReader : IDisposable
{
    ValueTask<RawRow?> ReadAsync(CancellationToken ct);
}

internal static class RowReaderFactory
{
    public static readonly string[] SupportedExtensions = [".csv", ".xlsx", ".xls"];

    public static bool IsSupported(string fileName) =>
        SupportedExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);

    public static IRowReader Open(Stream stream, string extension) => extension.ToLowerInvariant() switch
    {
        ".csv" => new CsvRowReader(stream),
        ".xlsx" or ".xls" => new ExcelRowReader(stream),
        _ => throw new JobFailedException($"Unsupported file type '{extension}'.")
    };
}

internal sealed class CsvRowReader(Stream stream) : IRowReader
{
    private readonly StreamReader _reader = new(stream);

    public async ValueTask<RawRow?> ReadAsync(CancellationToken ct)
    {
        var line = await _reader.ReadLineAsync(ct);
        return line is null ? null : new RawRow(line.Split(','), line);
    }

    public void Dispose() => _reader.Dispose();
}
