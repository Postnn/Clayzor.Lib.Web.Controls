using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Assets;

/// <summary>Выбирает единый каталог ресурсов для всей загрузки страницы.</summary>
public static class ClayAssetPath
{
    /// <summary>Локальная статика RCL при автономной разработке.</summary>
    public const string Local = "_content/Clayzor";

    /// <summary>Читает атомарно заменяемый указатель Styles при полном запросе страницы.</summary>
    public static string Resolve(IConfiguration configuration)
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

        return $"{uri.AbsoluteUri.TrimEnd('/')}/Clayzor/releases/{version}";
    }
}
