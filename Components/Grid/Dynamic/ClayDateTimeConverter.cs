using System.Globalization;
using Clayzor.Lib.Web.Settings;

namespace Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;

/// <summary>
/// Конвертация даты/времени из UTC в локальный часовой пояс.
/// Все методы принимают явное смещение — чистое, тестируемое поведение.
/// </summary>
public static class ClayDateTimeConverter
{
    /// <summary>
    /// Конвертирует UTC-дату в локальную с указанным смещением.
    /// </summary>
    /// <param name="utc">Дата в UTC (может быть null).</param>
    /// <param name="offset">Смещение локального пояса от UTC (напр. +03:00).</param>
    /// <returns>Локальная дата или null.</returns>
    public static DateTime? ConvertFromUtc(DateTime? utc, TimeSpan offset)
    {
        if (utc is null) return null;

        var utcValue = DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc);
        return utcValue + offset;
    }

    /// <summary>
    /// Форматирует дату с учётом смещения и строки формата.
    /// </summary>
    /// <param name="value">Сырое значение (DateTime или строка).</param>
    /// <param name="format">Строка формата .NET (напр. "dd.MM.yyyy" или "HH:mm") либо legacy "dd.mm.yy hh:mi".</param>
    /// <param name="offset">Смещение локального пояса (если null — без конвертации).</param>
    /// <returns>Отформатированная строка.</returns>
    public static string Format(object? value, string? format, TimeSpan? offset = null)
    {
        if (value is null) return "";

        DateTime? dt = value switch
        {
            DateTime d => d,
            DateTimeOffset dto => dto.UtcDateTime,
            TimeSpan t => DateTime.UnixEpoch.Add(t),
            string s when DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) => parsed,
            _ => null
        };

        if (dt is null) return value.ToString() ?? "";

        var local = offset.HasValue ? ConvertFromUtc(dt, offset.Value) : dt;
        var fmt = string.IsNullOrWhiteSpace(format) ? "G"
            : format == "dd.mm.yy hh:mi" ? "dd.MM.yy HH:mm"
            : format;

        return local is { } date
            ? ClayCorporateCulture.Current?.FormatDateTime(date, fmt) ?? date.ToString(fmt, CultureInfo.InvariantCulture)
            : "";
    }
}
