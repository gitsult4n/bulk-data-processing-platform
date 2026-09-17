using System.Globalization;
using System.Runtime.CompilerServices;
using ExcelDataReader;

namespace BulkDataProcessingPlatform.Api.Processing;

public sealed class InvalidFileException(string reason) : Exception(reason);

public static class FileReader
{
    public static readonly string[] Extensions = [".csv", ".xlsx", ".xls"];

    public static bool IsSupported(string fileName) =>
        Extensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase);

    public static async IAsyncEnumerable<string[]> Rows(Stream stream, string fileName, [EnumeratorCancellation] CancellationToken ct)
    {
        if (Path.GetExtension(fileName).Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            using var csv = new StreamReader(stream);
            while (await csv.ReadLineAsync(ct) is { } line)
                yield return line.Split(',');
            yield break;
        }

        using var excel = OpenExcel(stream);
        var headerWidth = 0;
        while (excel.Read())
        {
            ct.ThrowIfCancellationRequested();

            var width = excel.FieldCount;
            while (width > 0 && string.IsNullOrWhiteSpace(CellText(excel.GetValue(width - 1))))
                width--;
            if (headerWidth == 0)
                headerWidth = width;
            width = Math.Max(width, headerWidth);

            var cells = new string[width];
            for (var i = 0; i < width; i++)
                cells[i] = i < excel.FieldCount ? CellText(excel.GetValue(i)) : "";
            yield return cells;
        }
    }

    private static IExcelDataReader OpenExcel(Stream stream)
    {
        try
        {
            return ExcelReaderFactory.CreateReader(stream);
        }
        catch (Exception ex)
        {
            throw new InvalidFileException($"File is not a valid Excel workbook: {ex.Message}");
        }
    }

    private static string CellText(object? value) => value switch
    {
        null => "",
        double d => d.ToString("0.############", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
    };
}
