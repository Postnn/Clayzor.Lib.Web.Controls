namespace Clayzor.Lib.Web.Controls.Themes;

/// <summary>Плотность данных и контролов независимо от цветовой темы.</summary>
public enum ClayDensityPreference
{
    /// <summary>Обычная плотность с текущими размерами Clayzor.</summary>
    Comfortable,

    /// <summary>Компактная плотность для рабочих списков и форм.</summary>
    Compact,

    /// <summary>Суперкомпактная плотность для форм и таблиц с высокой насыщенностью.</summary>
    ExtraCompact,
}

/// <summary>Сериализация и отображаемые названия режимов плотности.</summary>
public static class ClayDensityCatalog
{
    /// <summary>Все доступные пользователю режимы.</summary>
    public static IReadOnlyList<ClayDensityPreference> Available { get; } =
        Array.AsReadOnly(Enum.GetValues<ClayDensityPreference>());

    /// <summary>Разбирает сохранённое значение с возвратом к обычной плотности.</summary>
    public static ClayDensityPreference Parse(string? value) => value switch
    {
        "compact" => ClayDensityPreference.Compact,
        "extra-compact" => ClayDensityPreference.ExtraCompact,
        _ => ClayDensityPreference.Comfortable,
    };

    /// <summary>Возвращает стабильное значение для хранения настройки.</summary>
    public static string Serialize(this ClayDensityPreference preference) => preference switch
    {
        ClayDensityPreference.Comfortable => "comfortable",
        ClayDensityPreference.Compact => "compact",
        ClayDensityPreference.ExtraCompact => "extra-compact",
        _ => throw new ArgumentOutOfRangeException(nameof(preference)),
    };

    /// <summary>Возвращает русское название режима.</summary>
    public static string Label(this ClayDensityPreference preference) => preference switch
    {
        ClayDensityPreference.Comfortable => "Обычная",
        ClayDensityPreference.Compact => "Компактная",
        ClayDensityPreference.ExtraCompact => "Суперкомпактная",
        _ => throw new ArgumentOutOfRangeException(nameof(preference)),
    };
}
