namespace Clayzor.Lib.Web.Controls.Components.Form;

internal static class ClayRequiredFeedback
{
    internal static string Resolve(string? message)
    {
        // MudBlazor substitutes a localized default for an empty string. A whitespace
        // validation entry still makes the form invalid but is not rendered as error text.
        var text = message?.Trim();
        return string.IsNullOrEmpty(text) ||
            text.TrimEnd('.', '!', '…') is "Введите значение" or "Заполните поле" or "Выберите значение"
            ? " "
            : message!;
    }
}
