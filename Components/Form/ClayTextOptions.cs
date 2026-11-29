namespace Clayzor.Lib.Web.Controls.Components.Form;

/// <summary>Настройки <see cref="ClayText"/>.</summary>
public sealed class ClayTextOptions : ClayInputOptions
{
    /// <summary>Максимальная длина значения; 0 снимает ограничение.</summary>
    public int MaxLength { get; set; }

    /// <summary>Дополнительный текст-подсказка вместо Label.</summary>
    public string? Placeholder { get; set; }

    /// <summary>Передавать изменения при вводе, а не только при потере фокуса.</summary>
    public bool Immediate { get; set; } = true;

    /// <summary>Тип поля ввода, включая скрытый ввод пароля.</summary>
    public MudBlazor.InputType InputType { get; set; } = MudBlazor.InputType.Text;
}
