using Microsoft.AspNetCore.Components;

namespace Clayzor.Lib.Web.Controls.Components.Tree;

/// <summary>Дополнительная команда панели дерева. Состояние вычисляется при отрисовке.</summary>
public sealed class ClayTreeCommand
{
    /// <summary>Значок кнопки.</summary>
    public required string Icon { get; init; }

    /// <summary>Подсказка и доступное имя кнопки.</summary>
    public required string Text { get; init; }

    /// <summary>Подробная подсказка. По умолчанию используется название команды.</summary>
    public Func<string?>? Tooltip { get; init; }

    /// <summary>Обработчик команды на странице.</summary>
    public required EventCallback OnClick { get; init; }

    /// <summary>Условие блокировки команды.</summary>
    public Func<bool>? IsDisabled { get; init; }

    /// <summary>Метка активной команды. При пустом значении метка скрыта.</summary>
    public Func<string?>? Badge { get; init; }
}
