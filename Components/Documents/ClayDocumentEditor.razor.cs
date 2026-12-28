using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Presence;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.DependencyInjection;
using Clayzor.Lib.Web.Controls.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Extensions.Options;

namespace Clayzor.Lib.Web.Controls.Components.Documents;

/// <summary>Один владелец маршрута, стандартных команд, фокуса и черновика для разных типов документов.</summary>
public partial class ClayDocumentEditor<TPage> where TPage:class,IClayDocumentPage
{
    [Inject] private IServiceProvider Services { get; set; }=null!;
    private ClayPresenceCircuit? _circuit;
    private bool _receiving;

    [Inject] private NavigationManager Navigation { get; set; }=null!;
    [Inject] private ClayDraftService Drafts { get; set; }=null!;
    [Inject] private ClayFormWindowService Windows { get; set; }=null!;
    [Inject] private ClayErrorService Errors { get; set; }=null!;
    [Inject] private DocumentChanges Changes { get; set; }=null!;
    [Inject] private ISnackbar Notice { get; set; }=null!;
    [Inject] private IJSRuntime JS { get; set; }=null!;
    [Inject] private IDialogService Dialogs { get; set; }=null!;

    /// <summary>Уникальный ключ формы и включённые возможности.</summary>
    [Parameter,EditorRequired] public ClayDocumentEditorOptions Options { get; set; }=null!;
    /// <summary>Самостоятельно загружает полный проверенный экземпляр.</summary>
    [Parameter,EditorRequired] public Func<DocumentEntry,CancellationToken,Task<TPage>> LoadAsync { get; set; }=null!;
    /// <summary>Предметные поля между шапкой и описанием.</summary>
    [Parameter,EditorRequired] public RenderFragment<TPage> Body { get; set; }=null!;
    /// <summary>Именованная область табличных частей.</summary>
    [Parameter] public RenderFragment<TPage>? Sections { get; set; }
    /// <summary>Связанные области с независимыми записями.</summary>
    [Parameter] public RenderFragment<TPage>? Related { get; set; }
    /// <summary>Дополнительные команды после стандартных.</summary>
    [Parameter] public RenderFragment<TPage>? DocumentCommands { get; set; }
    /// <summary>Обработчик перехода из истории подписей.</summary>
    [Parameter] public EventCallback<int> OnEmployee { get; set; }

    private readonly ClayEntityFormOptions _form=new() { MaxWidth="1100px",Class="clay-document-form" };
    private readonly ClayTextAreaOptions _description=new() { Label="Описание документа в архиве",DraftKey="description",Lines=2 };
    private readonly ClayToolbarButtonOptions _retry=new() { Text="Обновить",Icon=Icons.Material.Filled.Refresh };
    private readonly ClayToolbarButtonOptions _auto=new() { Text="Заполнить по данным формы",Icon=Icons.Material.Filled.AutoFixHigh };
    private readonly ClayToolbarButtonOptions _editDescription=new() { Text="Изменить описание",Icon=Icons.Material.Filled.Edit };
    private readonly ClayToolbarButtonOptions _applyDescription=new() { Text="Применить",Icon=Icons.Material.Filled.Save };
    private readonly ClayToolbarButtonOptions _cancelDescription=new() { Text="Отмена",Icon=Icons.Material.Filled.Close };
    private readonly ClayToolbarButtonOptions _cleanupButton=new() { Text="Повторить очистку",Icon=Icons.Material.Filled.Refresh };
    private readonly string _root="doc-"+Guid.NewGuid().ToString("N");
    private CancellationTokenSource _life=new();
    private Guid _subscription;
    private ClayDocumentEvents _events=null!;
    private ClayDraftRegistration? _draft,_previousDraft;
    private Task _savingDraft=Task.CompletedTask;
    private ClayEditorFocusScope? _focus;
    private IDialogReference? _cancel;
    private TPage? _page;
    private Exception? _ownedError;
    private string? _address,_message,_ownAddress;
    private DocumentEntry? _entry;
    private bool _finish,_modal;
    private bool _ready,_working,_loading=true,_closed,_disposed,_lateInput,_register,_cleanup,_closing,_external;
    private long _generation,_input;
    private bool WarnOnLeave => !_disposed && !_closed && !_closing &&
        (_working || _lateInput || _page?.View is { Modified:true } or { Unknown:true } or { Busy:true });
    private bool Current(TPage owner) => !_disposed && !_closed && ReferenceEquals(owner,_page);

    /// <inheritdoc/>
    protected override void OnInitialized() => Navigation.LocationChanged+=LocationChanged;

    private void LocationChanged(object? sender,LocationChangedEventArgs args)
    {
        if (_disposed || args.Location==_address) return;
        _=InvokeAsync(async ()=>
        {
            if (_disposed || args.Location!=Navigation.Uri) return;
            if (args.Location==_ownAddress) { _address=args.Location; _ownAddress=null; return; }
            await OpenAsync(args.Location);
            StateHasChanged();
        });
    }

    /// <inheritdoc/>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_closed && _finish)
        {
            // До window.close браузер должен получить рендер без NavigationLock.
            _finish=false;
            try { await JS.InvokeAsync<bool>("clayDialogResult.finish",null,null,null,false,null); }
            catch (JSDisconnectedException) { }
            return;
        }
        if (firstRender)
        {
            _circuit=Services.GetServices<CircuitHandler>().OfType<ClayPresenceCircuit>().SingleOrDefault();
            if (_circuit!=null) _circuit.Changed+=ConnectionChanged;
            await OpenAsync(Navigation.Uri);
            if (!_disposed) StateHasChanged();
            return;
        }
        if (_register && _page is {} model)
        {
            _register=false;
            await RegisterAsync(model);
            if (Current(model)) StateHasChanged();
            return;
        }
        if (_external && _ready && !_working && !_closing && !_cleanup && !_receiving &&
            _circuit?.Connected!=false && _page is {} target && !target.View.Unknown && !target.View.Busy)
        {
            _external=false;
            _receiving=true;
            try { await ReceiveAsync(target); }
            finally
            {
                _receiving=false;
                if (_external && Current(target)) StateHasChanged();
            }
        }
    }

    private void ConnectionChanged()
    {
        if (!_disposed && _circuit?.Connected==true && _page is {} owner && owner.View.Id>0)
            _=RequestRefreshAsync(owner);
    }

    // Сигнал не дожидается ответа БД, DOM или JS другого пользователя.
    private Task RequestRefreshAsync(TPage owner) => InvokeAsync(()=>
    {
        if (!Current(owner) || owner.View.Unknown) return;
        _external=true;
        if (_circuit?.Connected!=false) StateHasChanged();
    });

    private async Task OpenAsync(string address)
    {
        var generation=++_generation;
        _address=address;
        _modal=_closed=_ready=_lateInput=_external=_cleanup=_closing=_working=_register=false;
        _loading=true;
        _page=null;
        _message=null;
        Unsubscribe();
        var previous=_life;
        _life=new();
        previous.Cancel();
        previous.Dispose();
        var token=_life.Token;
        try
        {
            var old=_draft;
            _draft=null;
            if (old!=null) await old.DisposeAsync();
            var entry=DocumentEntry.Parse(new(address),Options.BasisFields);
            if (entry.Print)
            {
                // Печать — отдельный статический HTTP-ответ без редактора.
                Navigation.NavigateTo(address,forceLoad:true,replace:true);
                return;
            }
            var model=await LoadAsync(entry,token);
            if (_disposed || generation!=_generation || token.IsCancellationRequested) return;
            if (model.View.Id!=entry.Id || model.View.Employee<=0) throw new InvalidOperationException("Неверная цель редактора.");
            _entry=entry;
            Bind(model,true);
        }
        catch (Exception ex) when (generation==_generation && !_disposed)
        {
            Error(ex is FormatException ? ex.Message : "Не удалось открыть документ.",ex is FormatException ? null : ex);
        }
        catch (Exception) when (_disposed || token.IsCancellationRequested) { }
        finally { if (generation==_generation) _loading=false; }
    }

    private Task RetryAsync()
    {
        if (_page==null) return OpenAsync(Navigation.Uri);
        if (!_ready && !_working && !_cleanup) _register=true;
        return Task.CompletedTask;
    }

    private void Bind(TPage model,bool register)
    {
        Unsubscribe();
        _page=model;
        ClearOwnError();
        _events=new(()=>ChangedAsync(model),()=>IndependentAsync(model),
            (message,failure)=> { if (Current(model)) Error(message,failure); },_life.Token,_draft,_root+"-portal",
            open=>{ if (Current(model)) SetModal(open); });
        _lateInput=false;
        _register=register;
        _ready=!register;
        _message=null;
        var view=model.View;
        if (view.Id>0)
            _subscription=Changes.Subscribe(view.Type,view.Id,()=>RequestRefreshAsync(model));
    }

    private void SetModal(bool open)
    {
        if (_disposed) return;
        _modal=open;
        StateHasChanged();
    }

    private void Unsubscribe()
    {
        Changes.Release(_subscription);
        _subscription=Guid.Empty;
    }

    private async Task RegisterAsync(TPage model)
    {
        var view=model.View;
        var token=_life.Token;
        try
        {
            var input=_input;
            var registration=(_draft!=_previousDraft ? _draft : null)??await Drafts.RegisterRamHandleAsync(Options.FormKey,$"{view.Type}/{view.Id}",
                view.Employee.ToString(System.Globalization.CultureInfo.InvariantCulture),1,$"#{_root}, .{_root}-portal",Guid.NewGuid(),token);
            if (!Current(model)) { await registration.DisposeAsync(); return; }
            _draft=registration;
            _events=_events with { Draft=registration };
            if (registration.Restore.HasDraft)
            {
                if (input!=_input) throw new InvalidOperationException("Ввод изменился во время регистрации.");
                var typed=registration.Restore.TypedScopes?.GetValueOrDefault("main")??registration.Restore.TypedState;
                if (!string.IsNullOrEmpty(typed)) await model.RestoreAsync(typed,token);
                if (!Current(model)) return;
                if (input!=_input) throw new InvalidOperationException("Ввод изменился во время восстановления.");
                await registration.ApplyRawAsync(token);
            }
            if (!Current(model)) return;
            _ready=true;
            if (_previousDraft==null)
            {
                ClearOwnError();
                if (model.View.Modified) await ChangedAsync(model);
            }
        }
        catch (Exception ex)
        {
            if (Current(model)) Error("Не удалось подготовить черновик. Запись приостановлена.",ex);
        }
    }

    private void TrackInput(ChangeEventArgs args) => _input++;

    private async Task ChangedAsync(TPage model)
    {
        if (!Current(model) || _closing) return;
        _message=null;
        StateHasChanged();
        if (_draft is not {} draft || !_ready) return;
        var text=model.View.Modified || model.View.Unknown || _lateInput ? model.Draft : null;
        _savingDraft=PersistAsync(_savingDraft,draft,model,text);
        await _savingDraft;
    }

    private async Task PersistAsync(Task previous,ClayDraftRegistration draft,TPage owner,string? text)
    {
        try
        {
            await previous;
            if (_closing || !Current(owner) || draft!=_draft) return;
            if (text==null)
            {
                var state=await draft.ReadEditorScopeAsync("main",_life.Token);
                if (!_closing && Current(owner) && !owner.View.Modified && !_lateInput && draft==_draft)
                    await ClearMainAsync(draft,state.Revision,_life.Token);
                return;
            }
            var revision=await draft.SaveTypedScopeAsync("main",text,_life.Token);
            if (draft.IsEnabled && revision<=0) throw new InvalidOperationException("Не получена ревизия.");
        }
        catch (Exception ex)
        {
            if (Current(owner) && draft==_draft) Error("Черновик не сохранён. Проверьте подключение.",ex);
        }
    }

    private async Task DescribeAsync(TPage model,string? text)
    {
        if (!Current(model)) return;
        var state=model.View;
        try
        {
            if (state.DescriptionEdit!=null) model.Description(text??"");
            else if (state.Editable) await model.HeaderAsync(state.Header with { Description=text??"" },_events.Lifetime);
            await ChangedAsync(model);
        }
        catch (Exception ex) { if (Current(model)) Error("Проверьте описание.",ex); }
    }

    private async Task EditAsync(string? value)
    {
        if (_page is not {} model || _working) return;
        try { model.Description(value); await ChangedAsync(model); }
        catch (Exception ex) { if (Current(model)) Error("Правка описания недоступна.",ex); }
    }

    private Task AutomaticAsync()
    {
        if (_page is not {} model || _working) return Task.CompletedTask;
        model.AutomaticDescription();
        return ChangedAsync(model);
    }

    private async Task PrintAsync(bool messages)
    {
        if (_page?.View is not { Id:>0,Signs.HasForm:true } view || _working) return;
        try
        {
            var url=DocumentEntry.Address(new(Navigation.Uri),view.Id,true,messages);
            if (!await Windows.OpenAsync(url,Options.FormKey+".print",_life.Token))
                _message="Разрешите открытие окна печати.";
        }
        catch (Exception ex) { Error("Не удалось открыть печатную форму.",ex); }
    }

    private void ClearOwnError()
    {
        if (_ownedError==null) return;
        Errors.ClearIfCurrent(_ownedError);
        _ownedError=null;
    }

    private void Error(string? message,Exception? failure=null)
    {
        if (_disposed) return;
        if (failure==null) _message=message;
        else if (!ClayErrorService.IsSqlFailure(failure) && !Errors.IsCurrent(failure))
            Errors.ReportOperationFailure(message??"Операция не выполнена.",failure);
        for (var candidate=failure;candidate!=null;candidate=candidate.InnerException)
            if (Errors.IsCurrent(candidate)) { _ownedError=candidate; break; }
        StateHasChanged();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _disposed=true;
        ++_generation;
        Navigation.LocationChanged-=LocationChanged;
        if (_circuit!=null) _circuit.Changed-=ConnectionChanged;
        _life.Cancel();
        _life.Dispose();
        Unsubscribe();
        _cancel?.Close();
        if (_draft!=null) await _draft.DisposeAsync();
        if (_previousDraft!=null && _draft!=_previousDraft) await _previousDraft.DisposeAsync();
    }
}
