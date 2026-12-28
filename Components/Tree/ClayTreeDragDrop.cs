using Clayzor.Lib.Entities.Tree;
using Clayzor.Lib.Web.Controls.Components.Tree.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.SqlClient;
using Microsoft.JSInterop;

namespace Clayzor.Lib.Web.Controls.Components.Tree;

public partial class ClayTreeView
{
    [Inject] private IJSRuntime JS { get; set; } = default!;

    /// <summary>Перетаскиваемый узел (null — нет активного перетаскивания).</summary>
    private ClayTreeNode? _dragNode;

    /// <summary>Узел-цель под курсором и зона ('before'/'on'/'after').</summary>
    private ClayTreeNode? _dropTarget;
    private string _dropZone = "on";

    /// <summary>Допустим ли текущий дроп (для стиля индикатора).</summary>
    private bool _dropAllowed;

    private long _dragRevision;

    internal bool IsDragging => _dragNode is not null;

    internal void OnDragStart(ClayTreeNode node)
    {
        if (!Options.EnableDragDrop) return;
        _dragRevision++;
        _dropZone = "on";
        _dragNode = node;
    }

    internal void OnDragEnd()
    {
        if (_dragNode is null) return;
        _dragRevision++;
        _dragNode = null;
        _dropTarget = null;
        _dropAllowed = false;
        StateHasChanged();
    }

    /// <summary>
    /// Вызывается из dragover строки: определяет зону (JS) и допустимость дропа,
    /// обновляет индикатор.
    /// </summary>
    internal async Task OnDragOverAsync(ClayTreeNode target, double clientY, Microsoft.AspNetCore.Components.ElementReference rowRef)
    {
        if (_dragNode is not { } source) return;
        var revision = ++_dragRevision;
        try
        {
            var zone = await JS.InvokeAsync<string>("clayTreeDnd.zone", rowRef, clientY);
            if (revision != _dragRevision) return;
            var allowed = await IsDropAllowedAsync(source, target, zone);
            if (revision != _dragRevision) return;
            _dropZone = zone;
            _dropTarget = target;
            _dropAllowed = allowed;
            StateHasChanged();
        }
        catch (JSDisconnectedException) { /* circuit уже закрыт */ }
        catch (ObjectDisposedException) { /* JS-рантайм освобождён */ }
        catch (InvalidOperationException) { /* prerendering / нет JS */ }
    }

    /// <summary>Выполняет дроп: reorder или reparent, с подтверждением и обновлением.</summary>
    internal async Task OnDropAsync(ClayTreeNode target, double? clientY = null, ElementReference rowRef = default)
    {
        var dragged = _dragNode;
        var zone    = _dropZone;
        OnDragEnd();   // сбросить индикатор до диалогов

        if (dragged is null || target is null || !Options.EnableDragDrop) return;
        // Последний dragover может ещё ожидать JS или относиться к другой строке.
        var revision = _dragRevision;
        if (clientY.HasValue)
        {
            try { zone = await JS.InvokeAsync<string>("clayTreeDnd.zone", rowRef, clientY.Value); }
            catch (JSException) { return; }
            catch (ObjectDisposedException) { return; }
            if (revision != _dragRevision || zone is not ("on" or "before" or "after")) return;
        }
        if (ReferenceEquals(dragged, target)) return;
        if (!await IsDropAllowedAsync(dragged, target, zone) || revision != _dragRevision) return;

        if (zone == "on")
        {
            await DoReparentAsync(dragged, target, target);
        }
        else
        {
            // 'before'/'after' — вставка среди детей родителя цели.
            var dropParent = target.Parent;
            var sameParent = NodesShareParent(dragged, target);

            if (sameParent && Options.HierarchyMode == ClayTreeHierarchyMode.NestedSet)
            {
                await DoReorderAsync(dragged, target, zone);
            }
            else if (!sameParent)
            {
                // перенос в другой уровень = переподчинение родителю зоны дропа
                await DoReparentAsync(dragged, dropParent, target);
            }
            // sameParent && ParentKey => no-op (порядок не хранится)
        }
    }

    // ── Допустимость ─────────────────────────────────────────────────────────────

    private async Task<bool> IsDropAllowedAsync(ClayTreeNode dragged, ClayTreeNode target, string zone)
    {
        if (ReferenceEquals(dragged, target)) return false;

        // Нельзя переподчинить узел его собственному потомку (или самому себе).
        var effectiveParent = zone == "on" ? target : target.Parent;
        if (effectiveParent is not null)
        {
            if (ReferenceEquals(effectiveParent, dragged)) return false;
            if (await IsDescendantOfAsync(effectiveParent, dragged)) return false;
        }

        // Reorder в ParentKey бессмысленен.
        if (zone != "on" && NodesShareParent(dragged, target)
            && Options.HierarchyMode == ClayTreeHierarchyMode.ParentKey)
            return false;

        return true;
    }

    /// <summary>candidate является потомком ancestor?</summary>
    private async Task<bool> IsDescendantOfAsync(ClayTreeNode candidate, ClayTreeNode ancestor)
    {
        if (Options is null || candidate is null || ancestor is null) return false;

        if ((Options.HierarchyMode == ClayTreeHierarchyMode.NestedSet || Options.ReparentNodeAsync is not null)
            && candidate.Left.HasValue && candidate.Right.HasValue
            && ancestor.Left.HasValue && ancestor.Right.HasValue)
        {
            // candidate внутри поддерева ancestor
            return candidate.Left > ancestor.Left && candidate.Right < ancestor.Right;
        }

        if (Options.ReparentNodeAsync is not null) return true;

        // ParentKey (или нет L/R) — спрашиваем БД.
        if (candidate.RawId is null || ancestor.RawId is null) return false;
        return await Mutations.IsDescendantAsync(candidate.RawId, ancestor.RawId);
    }

    private static bool NodesShareParent(ClayTreeNode a, ClayTreeNode b)
        => ReferenceEquals(a.Parent, b.Parent);

    /// <summary>
    /// True, если перетаскиваемый узел уже находится в требуемой позиции относительно цели.
    /// No-op: узел уже непосредственно перед/после target — перемещение не меняет порядок.
    /// </summary>
    private static bool IsReorderNoOp(
        IReadOnlyList<ClayTreeNode> siblings,
        ClayTreeNode dragged,
        ClayTreeNode target,
        string zone)
    {
        var draggedIdx = -1;
        var targetIdx = -1;
        for (var i = 0; i < siblings.Count; i++)
        {
            if (ReferenceEquals(siblings[i], dragged)) draggedIdx = i;
            if (ReferenceEquals(siblings[i], target)) targetIdx = i;
        }
        if (draggedIdx < 0 || targetIdx < 0) return false;

        if (zone == "before" && draggedIdx + 1 == targetIdx) return true;
        if (zone == "after" && draggedIdx == targetIdx + 1) return true;
        return false;
    }

    // ── Операции ───────────────────────────────────────────────────────────────

    // При повторном чтении у нового уровня могут быть те же ID и L.
    // Проверяем всю цепочку экземпляров до текущих корней, включая родителя.
    private bool Attached(ClayTreeNode node)
    {
        for (var item = node; item != null; item = item.Parent)
            if (!(item.Parent?.Children ?? _roots).Contains(item)) return false;
        return true;
    }

    private async Task DoReparentAsync(ClayTreeNode dragged, ClayTreeNode? newParent, ClayTreeNode target)
    {
        var sourceParent = dragged.Parent;
        var targetParent = target.Parent;
        var options = Options;
        var draggedName = dragged.Text;
        var parentName  = newParent?.Text ?? "корень";
        var revision = _dragRevision;
        var confirmed = await ConfirmAsync(
            $"Вы уверены, что хотите сделать {draggedName} дочерним по отношению к {parentName}?");
        if (!confirmed || revision != _dragRevision || !Options.EnableDragDrop) return;

        // Сохранить стабильные идентификаторы до любых reload.
        var oldParent  = dragged.Parent;
        var oldParentId = oldParent?.Id;
        var newParentId = newParent?.Id;
        var draggedId  = dragged.Id;
        var sameParent = oldParentId == newParentId;

        await RunBusyAsync("Перемещение…", async () =>
        {
            if (revision != _dragRevision || !Options.EnableDragDrop || options != Options ||
                dragged.Parent != sourceParent || target.Parent != targetParent || !Attached(dragged) || !Attached(target)) return;
            try
            {
                if (Options.ReparentNodeAsync is { } reparent)
                {
                    if (!await reparent(dragged, newParent)) return;
                }
                else await Mutations.ReparentAsync(dragged.RawId!, newParent?.RawId);
            }
            catch (SqlException) { return; }

            await ReloadLevelAsync(oldParent);

            if (!sameParent)
            {
                // newParent мог быть уничтожен первой перезагрузкой — найти актуальный экземпляр.
                var freshNewParent = newParentId is null ? null : FindNodeById(newParentId);
                if (freshNewParent is not null || newParentId is null)
                    await ReloadLevelAsync(freshNewParent);
            }

            RestoreFocus(draggedId);
        });
    }

    private async Task DoReorderAsync(ClayTreeNode dragged, ClayTreeNode target, string zone)
    {
        var parent = dragged.Parent;
        var options = Options;
        var siblings = parent?.Children ?? _roots;
        if (!Attached(dragged) || !Attached(target) || parent?.LoadedAllChildren == false) return;
        var original = siblings.ToArray();

        // No-op: узел уже в требуемой позиции.
        if (!siblings.Contains(dragged) || !siblings.Contains(target) || IsReorderNoOp(siblings, dragged, target, zone))
            return;

        var message = dragged.Parent is null
            ? "Вы уверены, что хотите изменить порядок в рамках корневого уровня?"
            : $"Вы уверены, что хотите изменить порядок в рамках одной группы {dragged.Parent.Text}?";
        var revision = _dragRevision;
        var confirmed = await ConfirmAsync(message);
        if (!confirmed || revision != _dragRevision || !Options.EnableDragDrop) return;

        await RunBusyAsync("Перемещение…", async () =>
        {
            if (revision != _dragRevision || !Options.EnableDragDrop) return;
            if (options != Options || dragged.Parent != parent || target.Parent != parent ||
                !Attached(dragged) || !Attached(target) || !original.SequenceEqual(parent?.Children ?? _roots)) return;
            long newL = ComputeNewLeft(original, dragged, target, zone);

            try
            {
                if (Options.ReorderRelativeAsync is { } relative)
                {
                    var anchors = original.Where(x => x.Left == newL).ToArray();
                    if (anchors.Length != 1 || !await relative(dragged, target, anchors[0], zone == "after")) return;
                }
                else if (Options.ReorderNodeAsync is { } reorder)
                {
                    if (!await reorder(dragged, newL)) return;
                }
                else await Mutations.ReorderAsync(dragged.RawId!, dragged.Parent?.RawId, newL);
            }
            catch (SqlException) { return; }

            await ReloadLevelAsync(dragged.Parent);
            RestoreFocus(dragged.Id);
        });
    }

    /// <summary>
    /// Значение L для reorder с учётом направления перемещения.
    /// При движении вверх после цели используется следующий сосед или конец её поддерева.
    /// </summary>
    private static long ComputeNewLeft(IReadOnlyList<ClayTreeNode> siblings, ClayTreeNode dragged, ClayTreeNode target, string zone)
    {
        // Индекс цели среди сиблингов.
        var draggedIdx = -1;
        var targetIdx = -1;
        for (var i = 0; i < siblings.Count; i++)
        {
            if (ReferenceEquals(siblings[i], dragged)) draggedIdx = i;
            if (ReferenceEquals(siblings[i], target)) targetIdx = i;
        }
        if (draggedIdx < 0 || targetIdx < 0) throw new InvalidOperationException("Состав группы изменился.");
        if (zone == "before" && draggedIdx > targetIdx) return target.Left ?? 0L;

        if (zone == "after" && draggedIdx > targetIdx)
        {
            return targetIdx + 1 < siblings.Count
                ? siblings[targetIdx + 1].Left ?? 0L
                : target.Right is long right ? right + 1 : (target.Left ?? 0L) + 2;
        }

        // 'before' target → встаём перед target; сиблинг «после которого» — предыдущий.
        // 'after' при движении вниз использует L самой цели и меняет её на старую L переносимого.
        ClayTreeNode? afterSibling;
        if (zone == "after")
            afterSibling = target;
        else // before
            afterSibling = targetIdx > 0 ? siblings[targetIdx - 1] : null;

        if (afterSibling is null)
        {
            // Вставка в начало: берём L текущего первого сиблинга.
            var first = siblings.Count > 0 ? siblings[0] : null;
            return first?.Left ?? 0L;
        }

        return afterSibling.Left ?? 0L;
    }

    private void RestoreFocus(string nodeId)
    {
        var node = FindNodeById(nodeId);
        if (node is not null)
        {
            _selectedIds.Clear();
            _selectedIds.Add(node.Id);
        }
        StateHasChanged();
    }

    // ── Публичные геттеры индикатора (для ClayTreeNodeView) ─────────────────────

    internal bool IsCurrentDropTarget(ClayTreeNode node) => ReferenceEquals(_dropTarget, node);
    internal bool IsCurrentDropAllowed => _dropAllowed;
    internal string CurrentDropZone => _dropZone;
}
