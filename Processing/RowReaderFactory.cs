namespace BulkDataProcessingPlatform.Api.Processing;

public static class RowReaderFactory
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
