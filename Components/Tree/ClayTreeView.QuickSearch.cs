using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Components.Grid;

namespace Clayzor.Lib.Web.Controls.Components.Tree;

public partial class ClayTreeView
{
    private string _quickSearchText = string.Empty;
    private int _quickSearchRevision;

    /// <summary>Текущий текст быстрого поиска по текстовой колонке дерева.</summary>
    public string QuickSearchText => _quickSearchText;

    private bool HasQuickSearch => _quickSearchText.Length > 0;

    /// <summary>Применяет быстрый поиск поверх настраиваемого фильтра; пустой текст восстанавливает прежний режим.</summary>
    public async Task QuickSearchAsync(string? text)
    {
        var normalized = text?.Trim() ?? string.Empty;
        if (string.Equals(_quickSearchText, normalized, StringComparison.Ordinal))
            return;
        _quickSearchText = normalized;
        _quickSearchRevision++;
        await ApplyFilterAsync();
    }

    private ClayFilterGroupNode BuildEffectiveFilterRoot()
    {
        if (!HasQuickSearch)
            return _filterRoot;

        var root = new ClayFilterGroupNode();
        if (_filterRoot.Nodes.Count > 0)
            root.Nodes.Add(_filterRoot.Clone());
        root.Nodes.Add(new ColumnFilter
        {
            Column = Options.Schema.TextColumn,
            Operator = ColumnFilterOperator.Contains,
            Value = _quickSearchText,
            Source = ClayFilterSource.CompositeDialog,
        });
        return root;
    }
}
