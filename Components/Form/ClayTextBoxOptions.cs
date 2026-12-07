namespace Clayzor.Lib.Web.Controls.Components.Form;

/// <summary>Настройки <see cref="ClayTextBox"/>.</summary>
public sealed class ClayTextBoxOptions : ClayInputOptions
{
    /// <summary>Максимальная длина значения; 0 снимает ограничение.</summary>
    public int MaxLength { get; set; }

    /// <summary>Текст-подсказка в пустом поле.</summary>
    public string? Placeholder { get; set; }

    /// <summary>Передавать изменения при вводе, а не только при потере фокуса.</summary>
    public bool Immediate { get; set; } = true;

    /// <summary>Исключает значение из черновиков независимо от способа отображения.</summary>
    public bool Sensitive { get; set; }

    /// <summary>Тип поля ввода, включая скрытый ввод пароля.</summary>
    public MudBlazor.InputType InputType { get; set; } = MudBlazor.InputType.Text;
}
