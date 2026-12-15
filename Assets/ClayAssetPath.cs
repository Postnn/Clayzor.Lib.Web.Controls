using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Assets;

/// <summary>Выбирает единый каталог ресурсов для всей загрузки страницы.</summary>
/// <param name="Root">Корень CSS и JavaScript.</param>
/// <param name="Version">Метка кеша для общей публикации.</param>
public sealed record ClayAssetPath(string Root, string? Version)
{
    /// <summary>Локальная статика RCL при автономной разработке.</summary>
    public static ClayAssetPath Local { get; } = new("_content/Clayzor", null);

    /// <summary>Адрес общих библиотек в IIS. При автономном запуске используется локальный _content.</summary>
    public string? LibraryRoot { get; private init; }

    /// <summary>Формирует адрес сторонней статики с меткой конкретного комплекта библиотек.</summary>
    public string LibraryUrl(string file) => LibraryRoot is null
        ? $"_content/{file}"
        : $"{LibraryRoot}/{file}?v={LibraryVersion}";

    private string? LibraryVersion { get; init; }

    /// <summary>Добавляет версию к адресу файла без изменения физического пути.</summary>
    public string Url(string relativePath) =>
        Version is null ? $"{Root}/{relativePath}" : $"{Root}/{relativePath}?v={Version}";

    /// <summary>Читает атомарно заменяемый указатель Styles при полном запросе страницы.</summary>
    public static ClayAssetPath Resolve(IConfiguration configuration)
    {
        var path = configuration["ClayStyles:ActiveFile"];
        if (string.IsNullOrWhiteSpace(path))
            return Local;

        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var version = reader.ReadToEnd().Trim();
        if (version.Length is 0 or > 100 || version.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
            throw new InvalidDataException("Некорректная версия Styles в " + path);

        if (!Uri.TryCreate(configuration["URI_styles"], UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidDataException("Для общих ресурсов требуется абсолютный HTTP(S) адрес URI_styles.");

        var styles = uri.AbsoluteUri.TrimEnd('/');
        var assets = new ClayAssetPath($"{styles}/Clayzor", version);
        var hash = configuration["ClayLibraries:Hash"];
        if (string.IsNullOrEmpty(hash))
            return assets;
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Проверьте контрольную сумму ClayLibraries:Hash.");
        return assets with { LibraryRoot = $"{assets.Root}/Libraries", LibraryVersion = hash };
    }
}
