namespace Clayzor.Lib.Web.Controls.Components.Form;

/// <summary>Настройки одной секции фильтров.</summary>
public sealed class ClayFilterSectionOptions
{
    /// <summary>Доступное название группы.</summary>
    public string Label { get; set; } = "";

    /// <summary>Показывать полосу заголовка.</summary>
    public bool ShowHeader { get; set; } = true;

    /// <summary>Дополнительный CSS-класс секции.</summary>
    public string? Class { get; set; }
}
