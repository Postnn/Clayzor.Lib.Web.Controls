using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;

namespace Clayzor.Lib.Web.Controls.Services;

/// <summary>Параметры адреса формы. Посторонние ключи не влияют на проверку входа.</summary>
public static class ClayPageQuery
{
    /// <summary>Читает только объявленные одиночные параметры, сохраняя различие отсутствующего и пустого значения.</summary>
    public static Dictionary<string, StringValues> Parse(Uri address, params string[] names)
    {
        var query = QueryHelpers.ParseQuery(address.Query);
        var result = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            if (!query.TryGetValue(name, out var value)) continue;
            if (value.Count != 1) throw new FormatException($"Параметр «{name}» передан несколько раз.");
            result[name] = value;
        }
        return result;
    }
}
