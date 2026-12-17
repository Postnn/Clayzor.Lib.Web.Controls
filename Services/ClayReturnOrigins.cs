using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Services;

/// <summary>Проверка адреса окна, вызвавшего расширенный поиск ClaySelect.</summary>
public static class ClayReturnOrigins
{
    /// <summary>Общий и прикладной списки. Null отключает только ограничение по списку.</summary>
    public static IEnumerable<string>? For(IConfiguration config, string app)
    {
        if (!config.GetValue<bool>("ClaySelect:RestrictReturnOrigins")) return null;
        return config.GetSection("ClaySelect:ReturnOrigins").GetChildren()
            .Concat(config.GetSection($"{app}:ReturnOrigins").GetChildren())
            .Select(item => item.Value ?? "");
    }

    /// <summary>Принимает только точный HTTP(S) origin без пути, учётных данных и параметров.</summary>
    public static bool Allows(Uri address, string? origin, IEnumerable<string>? allowed) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var target) &&
        target.Scheme is "http" or "https" && target.UserInfo.Length == 0 &&
        target.GetLeftPart(UriPartial.Authority) == origin &&
        (allowed == null || origin == address.GetLeftPart(UriPartial.Authority) ||
         allowed.Contains(origin, StringComparer.OrdinalIgnoreCase));
}
