using System.Globalization;
using System.Text.RegularExpressions;

namespace Clayzor.Lib.Web.Controls.Components.Form;

/// <summary>Разбор ручного ввода по правилам календаря Clayzor.</summary>
public static partial class ClayDateText
{
    /// <summary>Подставляет пропущенные части из today. Пустой ввод даёт null, ошибочный возвращает false.</summary>
    public static bool TryParse(string? input, DateTime today, out DateTime? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(input))
            return true;

        var text = input.Trim();
        if (DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso))
        {
            value = iso;
            return true;
        }

        string day;
        string? month = null;
        string? year = null;
        if (Digits().IsMatch(text))
        {
            switch (text.Length)
            {
                case 1 or 2:
                    day = text;
                    break;
                case 4 or 6 or 8:
                    day = text[..2];
                    month = text[2..4];
                    year = text.Length > 4 ? text[4..] : null;
                    break;
                default:
                    return false;
            }
        }
        else
        {
            var match = SeparatedDate().Match(text);
            if (!match.Success)
                return false;
            day = match.Groups["day"].Value;
            month = match.Groups["month"].Value;
            year = match.Groups["year"].Success ? match.Groups["year"].Value : null;
        }

        var d = int.Parse(day, CultureInfo.InvariantCulture);
        var m = month is null ? today.Month : int.Parse(month, CultureInfo.InvariantCulture);
        var y = year is null ? today.Year : int.Parse(year, CultureInfo.InvariantCulture);
        if (year?.Length == 2)
            y += y <= 50 ? 2000 : 1900;

        if (y is < 1 or > 9999 || m is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(y, m))
            return false;

        value = new DateTime(y, m, d);
        return true;
    }

    [GeneratedRegex(@"\A[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Digits();

    [GeneratedRegex(@"\A(?<day>[0-9]{1,2})\s*[-./]\s*(?<month>[0-9]{1,2})(?:\s*[-./]\s*(?<year>[0-9]{2}|[0-9]{4}))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SeparatedDate();
}
