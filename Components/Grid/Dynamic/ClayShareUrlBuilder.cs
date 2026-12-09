using System.Globalization;
using System.Web;

namespace Clayzor.Lib.Web.Controls.Components.Grid.Dynamic;

/// <summary>
/// Построитель URL для «Поделиться». Чистая функция — тестируется без браузера и DI.
/// </summary>
public static class ClayShareUrlBuilder
{
    /// <summary>
    /// Имя query-параметра sharedId. Пока константа (подтверждение заказчика — SH0, решение 8).
    /// </summary>
    public const string SharedIdParam = "sharedId";

    /// <summary>
    /// Строит адрес с явно заданной областью хоста либо с ID самостоятельного грида.
    /// Фильтры, сортировка, страница и фрагмент из исходного URL не копируются.
    /// </summary>
    /// <param name="currentUrl">Текущий абсолютный URL страницы (NavigationManager.Uri).</param>
    /// <param name="gridIdParam">Имя query-параметра идентификатора грида.</param>
    /// <param name="sharedId">Код общей настройки; null означает выход из общего режима.</param>
    /// <param name="hostContext">Канонические параметры области, построенные страницей-владельцем.</param>
    /// <returns>Абсолютный URL текущего грида и области.</returns>
    public static string BuildShareUrl(string currentUrl, string gridIdParam, int? sharedId,
        IReadOnlyDictionary<string, string>? hostContext = null)
    {
        var uri = new Uri(currentUrl);
        var baseUrl = uri.GetLeftPart(UriPartial.Path);

        var filtered = new List<(string Key, string? Value)>();
        if (hostContext is not null)
            filtered.AddRange(hostContext.Where(pair => !string.Equals(pair.Key, SharedIdParam, StringComparison.OrdinalIgnoreCase))
                .Select(pair => (pair.Key, (string?)pair.Value)));
        else if (HttpUtility.ParseQueryString(uri.Query)[gridIdParam] is { } gridIdValue)
            filtered.Add((gridIdParam, gridIdValue));

        if (sharedId is int id)
            filtered.Add((SharedIdParam, id.ToString(CultureInfo.InvariantCulture)));

        // Собираем query-строку с URL-кодированием
        var queryParts = filtered
            .Select(p => $"{HttpUtility.UrlEncode(p.Key)}={HttpUtility.UrlEncode(p.Value)}");
        var query = string.Join("&", queryParts);

        return query.Length > 0 ? $"{baseUrl}?{query}" : baseUrl;
    }
}
