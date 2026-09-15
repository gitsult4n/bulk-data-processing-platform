using System.Globalization;
using ExcelDataReader;

namespace BulkDataProcessingPlatform.Api.Processing;

internal sealed class ExcelRowReader : IRowReader
{
    private readonly IExcelDataReader _reader;
    private int _headerWidth = -1;

    public ExcelRowReader(Stream stream)
    {
        try
        {
            _reader = ExcelReaderFactory.CreateReader(stream);
        }
        catch (Exception ex)
        {
            throw new JobFailedException($"File is not a valid Excel workbook: {ex.Message}");
        }
    }

    public ValueTask<RawRow?> ReadAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (!_reader.Read())
            return ValueTask.FromResult<RawRow?>(null);

        var width = _reader.FieldCount;
        while (width > 0 && IsEmpty(_reader.GetValue(width - 1)))
            width--;

        if (_headerWidth < 0)
            _headerWidth = width;
        else if (width < _headerWidth)
            width = _headerWidth;

        var cells = new string[width];
        for (var i = 0; i < width; i++)
            cells[i] = i < _reader.FieldCount ? CellToString(_reader.GetValue(i)) : string.Empty;

        return ValueTask.FromResult<RawRow?>(new RawRow(cells, string.Join(",", cells)));
    }

    public void Dispose() => _reader.Dispose();

    private static bool IsEmpty(object? value) =>
        value is null || (value is string s && string.IsNullOrWhiteSpace(s));

    private static string CellToString(object? value) => value switch
    {
        null => string.Empty,
        string s => s,
        double d => d.ToString("0.############", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
    };
}
