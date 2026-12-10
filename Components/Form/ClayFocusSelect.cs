using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;

namespace Clayzor.Lib.Web.Controls.Components.Form;

/// <summary>Список фильтра, который переводит фокус после принятого пользовательского выбора.</summary>
public sealed class ClayFocusSelect<T> : MudSelect<T>
{
    [Inject] private IJSRuntime JS { get; set; } = null!;

    private ClayEditorFocusClient? _focus;
    private bool _menuWasOpen;
    private bool CanAdvance => !Disabled && !ReadOnly && !MultiSelection;

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        _focus = new(JS);
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        UserAttributes = UserAttributes is null ? new() : new(UserAttributes);
        if (CanAdvance && _focus is not null)
        {
            UserAttributes["data-clay-fixed-picker"] = _focus.Key;
            UserAttributes["data-clay-focus-editor"] = "";
        }
        else
        {
            UserAttributes.Remove("data-clay-fixed-picker");
            UserAttributes.Remove("data-clay-focus-editor");
        }
        base.OnParametersSet();
    }

    /// <inheritdoc />
    protected override async Task SetValueAndUpdateTextAsync(T? value, bool updateText = true, bool force = false)
    {
        var request = CanAdvance && value is not null && _focus is not null ? await _focus.ClaimAsync() : null;
        await base.SetValueAndUpdateTextAsync(value, updateText, force);
        if (_focus is not null && CanAdvance && !HasErrors && EqualityComparer<T?>.Default.Equals(ReadValue, value))
            await _focus.CompleteAsync(request);
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender);
        var wasOpen = _menuWasOpen;
        _menuWasOpen = Open;
        if (!wasOpen || Open || !CanAdvance || HasErrors || ReadValue is not { } value || _focus is null)
            return;

        // MudSelect does not emit ValueChanged when the user confirms the current item.
        var request = await _focus.ClaimAsync(alreadySelected: true);
        if (CanAdvance && !Open && !HasErrors && EqualityComparer<T?>.Default.Equals(ReadValue, value))
            await _focus.CompleteAsync(request);
    }

    /// <inheritdoc />
    protected override async ValueTask DisposeAsyncCore()
    {
        if (_focus is not null)
            await _focus.DisposeAsync();
        await base.DisposeAsyncCore();
    }
}
