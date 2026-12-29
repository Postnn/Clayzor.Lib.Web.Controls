using System.Globalization;
using System.Text.Json;
using Microsoft.JSInterop;

namespace Clayzor.Lib.Web.Controls.Components.Documents;

/// <summary>Зона конкретного браузера для статического ответа. Хранить смещение на момент открытия недостаточно.</summary>
public static class DocumentTime
{
    /// <summary>Определяет зону до перехода в печать без добавления сценариев в статический HTML.</summary>
    internal static async Task<TimeZoneInfo?> ClientAsync(IJSRuntime js,CancellationToken ct)
    {
        try
        {
            await using var clock=await js.InvokeAsync<IJSObjectReference>("Intl.DateTimeFormat",ct);
            if (clock==null) return null;
            var options=await clock.InvokeAsync<JsonElement>("resolvedOptions",ct);
            return options.TryGetProperty("timeZone",out var id) ? Resolve(id.GetString()) : null;
        }
        catch (JSException) { return null; }
    }

    /// <summary>Принимает только идентификатор системной зоны IANA. Несуществующая зона не выбирает часы сервера.</summary>
    public static TimeZoneInfo? Resolve(string? id) =>
        id is { Length:>0 and <=100 } && id[0]!='/' &&
        id.All(ch=>char.IsAsciiLetterOrDigit(ch) || ch is '/' or '-' or '+' or '_') &&
        TimeZoneInfo.TryFindSystemTimeZoneById(id,out var zone) ? zone : null;

    /// <summary>Время события пересчитывается с учётом сезонного смещения. При неизвестной зоне явно подписывается UTC.</summary>
    public static string Display(DateTime value,TimeZoneInfo? zone)
    {
        var utc=DateTime.SpecifyKind(value,DateTimeKind.Utc);
        const string format="dd.MM.yyyy HH:mm:ss";
        return zone==null ? utc.ToString(format,CultureInfo.InvariantCulture)+" UTC" :
            TimeZoneInfo.ConvertTimeFromUtc(utc,zone).ToString(format,CultureInfo.InvariantCulture);
    }
}
