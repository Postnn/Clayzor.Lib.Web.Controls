using Clayzor.Lib.Web.Controls.Components.Tree.Models;

namespace Clayzor.Lib.Web.Controls.Components.Tree;

/// <summary>
/// Пользовательский пункт контекстного меню узла дерева.
/// </summary>
public sealed class ClayTreeMenuItem
{
    /// <summary>Подпись пункта меню. Обязательна.</summary>
    public required string Label { get; init; }

    /// <summary>Возвращает подпись для конкретного узла; при null используется <see cref="Label"/>.</summary>
    public Func<ClayTreeNode, string?>? GetLabel { get; init; }

    /// <summary>Иконка (значение из <c>MudBlazor.Icons</c>). null — без иконки.</summary>
    public string? Icon { get; init; }

    /// <summary>Возвращает иконку для конкретного узла; при null используется <see cref="Icon"/>.</summary>
    public Func<ClayTreeNode, string?>? GetIcon { get; init; }

    /// <summary>
    /// Действие при выборе пункта. Получает узел, на котором открыто меню.
    /// Обновление данных/дерева при необходимости выполняет само приложение
    /// (например, вызовом <c>ReloadAsync</c> через ссылку на дерево).
    /// </summary>
    public required Func<ClayTreeNode, Task> OnExecute { get; init; }
}
