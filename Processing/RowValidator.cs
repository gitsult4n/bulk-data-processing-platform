using System.Net.Mail;
using System.Text.RegularExpressions;

namespace BulkDataProcessingPlatform.Api.Processing;

internal readonly record struct ColumnMap(int Name, int Email, int Phone, int City, int Count);
internal readonly record struct ValidRow(int RowNumber, string Name, string Email, string? Phone, string? City);
internal readonly record struct ErrorRow(int RowNumber, string Reason, string RawLine);

internal static partial class RowValidator
{
    private const int MaxRawLine = 1000;

    [GeneratedRegex(@"^\+?\d{7,15}$")]
    private static partial Regex PhoneRegex();

    public static ColumnMap ParseHeader(string header)
    {
        var names = header.Split(',').Select(h => h.Trim().Trim('"').ToLowerInvariant()).ToArray();
        int Find(params string[] aliases) => Array.FindIndex(names, aliases.Contains);

        var map = new ColumnMap(
            Find("name", "fullname", "full_name"),
            Find("email"),
            Find("phone", "phonenumber", "phone_number"),
            Find("city"),
            names.Length);

        if (map.Name < 0 || map.Email < 0)
            throw new JobFailedException("Header must contain 'name' and 'email' columns.");

        return map;
    }

    public static bool TryParse(int rowNumber, string line, ColumnMap map, out ValidRow valid, out ErrorRow error)
    {
        valid = default;
        error = default;

        var cells = line.Split(',');
        if (cells.Length != map.Count)
        {
            error = new ErrorRow(rowNumber, $"COLUMN_COUNT: expected {map.Count} got {cells.Length}", Truncate(line));
            return false;
        }

        var name = Cell(cells, map.Name);
        var email = Cell(cells, map.Email);
        var phone = Cell(cells, map.Phone)?.Replace(" ", "").Replace("-", "");
        var city = Cell(cells, map.City);

        var reasons = new List<string>(2);

        if (name is null) reasons.Add("NAME_REQUIRED");
        else if (name.Length > 200) reasons.Add("NAME_TOO_LONG");

        if (email is null) reasons.Add("EMAIL_REQUIRED");
        else if (email.Length > 254) reasons.Add("EMAIL_TOO_LONG");
        else if (!MailAddress.TryCreate(email, out _) || email.IndexOf('.', email.IndexOf('@')) < 0) reasons.Add("EMAIL_INVALID");

        if (phone is not null && (phone.Length > 20 || !PhoneRegex().IsMatch(phone))) reasons.Add("PHONE_INVALID");
        if (city is not null && city.Length > 100) reasons.Add("CITY_TOO_LONG");

        if (reasons.Count > 0)
        {
            error = new ErrorRow(rowNumber, string.Join(";", reasons), Truncate(line));
            return false;
        }

        valid = new ValidRow(rowNumber, name!, email!, phone, city);
        return true;
    }

    private static string? Cell(string[] cells, int index)
    {
        if (index < 0 || index >= cells.Length) return null;
        var value = cells[index].Trim().Trim('"');
        return value.Length == 0 ? null : value;
    }

    private static string Truncate(string s) => s.Length <= MaxRawLine ? s : s[..MaxRawLine];
}
