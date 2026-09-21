using System.Diagnostics.CodeAnalysis;
using System.Net.Mail;
using System.Text.RegularExpressions;
using BulkDataProcessingPlatform.Api.Entities;

namespace BulkDataProcessingPlatform.Api.Processing;

public sealed record ColumnMap(int Name, int Email, int Phone, int City, int Count);

public static partial class RowValidator
{
    [GeneratedRegex(@"^\+?\d{7,15}$")]
    private static partial Regex PhoneRegex();

    public static ColumnMap ParseHeader(string[] header)
    {
        var names = header.Select(h => h.Trim().Trim('"').ToLowerInvariant()).ToArray();
        int Find(params string[] aliases) => Array.FindIndex(names, aliases.Contains);

        var map = new ColumnMap(
            Find("name", "fullname", "full_name"),
            Find("email"),
            Find("phone", "phonenumber", "phone_number", "mobile"),
            Find("city"),
            names.Length);

        if (map.Name < 0 || map.Email < 0)
            throw new InvalidFileException("Header must contain 'name' and 'email' columns.");

        return map;
    }

    public static bool TryParse(string[] cells, ColumnMap map, [NotNullWhen(true)] out Customer? customer, [NotNullWhen(false)] out string? error)
    {
        customer = null;
        error = null;

        if (cells.Length != map.Count)
        {
            error = $"COLUMN_COUNT: expected {map.Count} got {cells.Length}";
            return false;
        }

        var name = Cell(cells, map.Name);
        var email = Cell(cells, map.Email);
        var phone = Cell(cells, map.Phone)?.Replace(" ", "").Replace("-", "");
        var city = Cell(cells, map.City);

        var reasons = new List<string>();
        if (name is null) reasons.Add("NAME_REQUIRED");
        else if (name.Length > 200) reasons.Add("NAME_TOO_LONG");

        if (email is null) reasons.Add("EMAIL_REQUIRED");
        else if (email.Length > 254) reasons.Add("EMAIL_TOO_LONG");
        else if (!MailAddress.TryCreate(email, out _) || email.IndexOf('.', email.IndexOf('@')) < 0) reasons.Add("EMAIL_INVALID");

        if (phone is not null && !PhoneRegex().IsMatch(phone)) reasons.Add("PHONE_INVALID");
        if (city is not null && city.Length > 100) reasons.Add("CITY_TOO_LONG");

        if (reasons.Count > 0)
        {
            error = string.Join(";", reasons);
            return false;
        }

        customer = new Customer { Name = name, Email = email, PhoneNumber = phone, City = city };
        return true;
    }

    private static string? Cell(string[] cells, int index)
    {
        if (index < 0) return null;
        var value = cells[index].Trim().Trim('"');
        return value.Length == 0 ? null : value;
    }
}
