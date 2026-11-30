namespace Clayzor.Lib.Web.Controls.Components.Form;

/// <summary>Размещение подписи относительно поля ввода.</summary>
public enum ClayLabelPlacement
{
    /// <summary>Подпись над полем.</summary>
    Above,

    /// <summary>Подпись слева от поля на широком экране и над ним на узком.</summary>
    Left,
}

/// <summary>Настройки общего каркаса поля формы.</summary>
public sealed class ClayFieldOptions
{
    /// <summary>Подпись поля без служебной метки обязательности.</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>Добавляет к подписи метку обязательности.</summary>
    public bool Required { get; set; }

    /// <summary>Размещение подписи относительно контрола.</summary>
    public ClayLabelPlacement Placement { get; set; } = ClayLabelPlacement.Above;

    /// <summary>Идентификатор input, связываемый с label.</summary>
    public string? For { get; set; }
}
