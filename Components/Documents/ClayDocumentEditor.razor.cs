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
    private CancellationTokenSource _clientReads=new();
    private ClayPresenceTarget? _watched,_target;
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
    /// <summary>Только для повторного отображения внутри того же живого редактора. У новой формы свой владелец.</summary>
    [CascadingParameter(Name=nameof(ClayDocumentDraftOwner))] private ClayDocumentDraftOwner? DraftOwner { get; set; }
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

    private readonly ClayEntityFormOptions _form=new() { MaxWidth="100%",Class="clay-document-form" };
    private readonly ClayTextAreaOptions _description=new() { Label="Описание документа в архиве",DraftKey="description",Lines=2 };
    private readonly ClayToolbarButtonOptions _retryDraft=new() { Text="Повторить восстановление",Icon=Icons.Material.Filled.Refresh };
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
    private ClayDocumentDraftOwner _draftOwner=null!;
    private ClayEditorFocusScope? _focus;
    private IDialogReference? _cancel;
    private TPage? _page;
    private Exception? _ownedError,_outcomeError;
    private string? _address,_message,_ownAddress;
    private DocumentEntry? _entry;
    private bool _finish,_modal;
    private bool _ready,_working,_loading=true,_closed,_disposed,_lateInput,_register,_cleanup,_closing,_external;
    private long _generation,_input;
    private bool AwaitingRestore => !_ready && !_cleanup && !_working;
    private bool Unresolved => _page?.View.Unknown==true || _draftOwner?.ProtectedInput!=null;
    private bool WarnOnLeave => !_disposed && !_closed && !_closing &&
        (_working || _lateInput || Unresolved || _page!=null && AwaitingRestore || _page?.View is { Modified:true } or { Unknown:true } or { Busy:true });
    private bool Current(TPage owner) => !_disposed && !_closed && ReferenceEquals(owner,_page);

    /// <inheritdoc/>
    protected override void OnInitialized()
    {
        Navigation.LocationChanged+=LocationChanged;
        Errors.OnChanged+=ErrorChanged;
    }

    private bool OutcomeInBar => _outcomeError!=null && Errors.IsCurrent(_outcomeError);

    private void ErrorChanged()
    {
        if (_disposed || _outcomeError==null || OutcomeInBar) return;
        _outcomeError=null;
        _=InvokeAsync(StateHasChanged);
    }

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
            _circuit?.Connected!=false && _page is {} target && !target.View.Unknown && !target.View.Busy && !_modal)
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
        if (_disposed) return;
        // Ответ JS на чтение со старого соединения может не прийти вообще.
        // Отзываем только ожидание состояния панели, без отмены сохранения или защитной записи.
        var previous=_clientReads;
        _clientReads=new();
        previous.Cancel();
        previous.Dispose();
        if (_circuit?.Connected==true && _page is {} owner) _=RequestRefreshAsync(owner);
    }

    // Потеря видимости важнее открытого вопроса, запрета повтора и неподтверждённого ввода.
    private Task RequestRefreshAsync(TPage owner)
    {
        _=InvokeAsync(async ()=>
        {
            if (!Current(owner)) return;
            if (!await CheckAccessAsync(owner)) return;
            if (!Current(owner) || owner.View.Unknown || owner.View.Id==0) return;
            _external=true;
            if (_circuit?.Connected!=false) StateHasChanged();
        });
        return Task.CompletedTask;
    }

    private ClayPresenceTarget? Presence(TPage? model)
    {
        if (model==null || model.Presence is not {} target) return _watched=_target=null;
        if (_target==target) return _watched;
        _target=target;
        return _watched=new(target.Key,async (principal,ct)=>
        {
            ClayPresenceAccess? access;
            try { access=await target.AuthorizeAsync(principal,ct); }
            catch (Exception ex) when (model.AccessLost(ex)) { access=null; }
            if (access==null && !ct.IsCancellationRequested)
                await InvokeAsync(async ()=>
                {
                    if (_target==target && Current(model) && !ct.IsCancellationRequested) await DeniedAsync(model);
                });
            return access;
        });
    }

    private async Task<bool> CheckAccessAsync(TPage model)
    {
        if (!Current(model)) return false;
        var token=_life.Token;
        try
        {
            var visible=await model.CheckAccessAsync(token);
            if (!Current(model) || token.IsCancellationRequested) return false;
            if (visible) return true;
            await DeniedAsync(model);
        }
        catch (Exception ex) when (Current(model) && !token.IsCancellationRequested)
        {
            if (model.AccessLost(ex)) await DeniedAsync(model);
            else Error("Не удалось проверить доступ. Ввод сохранён.",ex);
        }
        catch (Exception) when (!Current(model) || token.IsCancellationRequested) { }
        return false;
    }

    private async Task DeniedAsync(TPage model)
    {
        if (!Current(model)) return;
        ++_generation;
        ++_reading;
        model.RevokeAccess();
        _draftOwner=new();
        _target=_watched=null;
        Unsubscribe();
        _page=null;
        _entry=null;
        _ready=_register=_working=_external=_lateInput=_modal=_cleanup=_closing=_loading=false;
        var draft=_draft;
        var previousDraft=_previousDraft;
        _draft=_previousDraft=null;
        var lifetime=_life;
        _life=new();
        lifetime.Cancel();
        lifetime.Dispose();
        _cancel?.Close();
        _cancel=null;
        ClearOwnError();
        Notice.Clear();
        _message="Документ недоступен. Проверьте текущего сотрудника и право просмотра.";
        StateHasChanged();
        // Не ждём завершения ввода для скрытия DOM. Прежняя область никогда не передаётся новому субъекту.
        foreach (var registration in new[]{draft,previousDraft}.OfType<ClayDraftRegistration>().Distinct())
        {
            try { await registration.CloseRamAsync(); }
            catch (Exception)
            {
                try { await registration.DisposeAsync(); }
                catch (Exception ex) when (ex is JSException or JSDisconnectedException or ObjectDisposedException) { }
            }
        }
    }

    private async Task OpenAsync(string address,bool retry=false)
    {
        var generation=++_generation;
        // Смена адреса создаёт другую область. Повтор загрузки меняет только поколение ответа.
        if (!retry || address!=_address)
            _draftOwner=generation==1 && DraftOwner!=null ? DraftOwner : new();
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
        if (_page==null) return OpenAsync(Navigation.Uri,retry:true);
        if (!_ready && !_working && !_cleanup) _register=true;
        return Task.CompletedTask;
    }

    private void Bind(TPage model,bool register)
    {
        Unsubscribe();
        _page=model;
        if (Drafts.IsEnabled) model.AttachDraft(_draftOwner,ct=>ProtectInputAsync(model,ct));
        ClearOwnError();
        _events=new(()=>ChangedAsync(model),()=>IndependentAsync(model),
            (message,failure)=>
            {
                if (!Current(model)) return;
                if (model.AccessLost(failure)) _=DeniedAsync(model);
                else Error(message,failure);
            },_life.Token,_draft,_root+"-portal",
            open=>{ if (Current(model)) SetModal(open); })
        {
            Reconcile=(through,keys)=>ChangedAsync(model,(through,keys)),
            CurrentInput=()=>Current(model) && !_closing && _ready && !Unresolved ? _input : null
        };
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
                view.Employee.ToString(System.Globalization.CultureInfo.InvariantCulture),2,$"#{_root}, .{_root}-portal",_draftOwner.Instance,token);
            if (!Current(model)) { await registration.DisposeAsync(); return; }
            _draft=registration;
            _events=_events with { Draft=registration };
            if (registration.IsEnabled && (registration.Restore.HasDraft || _draftOwner.ProtectedInput!=null))
            {
                if (input!=_input || registration.IsEnabled &&
                    (await registration.ReadEditorCloseStateAsync(token)).Revision!=registration.Restore.Revision)
                    throw new InvalidOperationException("Ввод изменился во время регистрации.");
                var typed=_draftOwner.ForRestore(registration.Restore.TypedScopes?.GetValueOrDefault("main")??
                    registration.Restore.TypedState);
                if (_draftOwner.FinishedRevision(typed) is long stored)
                {
                    if (!await CheckAccessAsync(model)) return;
                    // Поздний ввод принадлежит пользователю. CAS допустим лишь на ревизии отправки.
                    if (input!=_input || _draftOwner.FinishedRevision(typed)!=stored ||
                        stored>registration.Restore.Revision ||
                        stored==registration.Restore.Revision && !await ClearMainAsync(registration,stored,token))
                        throw new InvalidOperationException("Ввод изменился после подписи.");
                }
                else if (!string.IsNullOrEmpty(typed)) await model.RestoreAsync(typed,token);
                if (_draftOwner.ProtectedInput!=null && !model.View.Unknown)
                    throw new InvalidOperationException("Не завершено восстановление защищённой операции.");
                if (!Current(model)) return;
                if (input!=_input) throw new InvalidOperationException("Ввод изменился во время восстановления.");
                if (!model.View.Unknown) await registration.ApplyRawAsync(token);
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
            if (Current(model) && model.AccessLost(ex)) { await DeniedAsync(model); return; }
            if (Current(model)) Error("Не удалось подготовить черновик. Запись приостановлена.",ex);
        }
    }

    private void TrackInput(ChangeEventArgs args) => _input++;

    private async Task ChangedAsync(TPage model,(long Through,string[] Keys)? accepted=null)
    {
        if (!Current(model) || _closing) return;
        _message=null;
        StateHasChanged();
        if (_draft is not {} draft || !_ready) return;
        _savingDraft=PersistAsync(_savingDraft,draft,model,accepted);
        await _savingDraft;
    }

    private async Task PersistAsync(Task previous,ClayDraftRegistration draft,TPage owner,(long Through,string[] Keys)? accepted)
    {
        try
        {
            await previous;
            if (_closing || !Current(owner) || draft!=_draft || !draft.IsEnabled) return;
            // Снимок формируем только после предыдущей записи. Поздний autosave не может затереть запрет повтора.
            var view=owner.View;
            if (accepted is {} fields && !Unresolved && !_lateInput && view.Unconfirmed==null)
            {
                // На той же очереди, что и обычный снимок. Удалять ввод после принятого решения нельзя.
                var updated=view.Modified ? owner.Draft : null;
                var sent=_draftOwner.Revision;
                var input=_input;
                long stored;
                try { stored=await draft.ReconcileEditorFieldsAsync("main",fields.Through,fields.Keys,updated,_life.Token); }
                catch (JSException) when (Current(owner) && !_closing && !Unresolved)
                {
                    // Повторяется только доставка того же локального снимка и только при подтверждённом отсутствии
                    // записи. При потерянном ответе, новой ревизии или вводе остаётся обычная сверка редактора.
                    var health=await draft.GetHealthAsync(_life.Token);
                    if (!health.Healthy || health.Revision!=fields.Through || health.PersistedRevision!=fields.Through ||
                        !Current(owner) || draft!=_draft || _closing || _input!=input || owner.View.Revision!=view.Revision ||
                        _draftOwner.Revision!=sent || _lateInput || Unresolved) throw;
                    stored=await draft.ReconcileEditorFieldsAsync("main",fields.Through,fields.Keys,updated,_life.Token);
                }
                if (stored<=fields.Through) throw new InvalidOperationException("Не подтверждена замена ввода.");
                if (updated!=null && Current(owner) && draft==_draft) _draftOwner.Delivered(sent);
                return;
            }
            if (!view.Modified && view.Unconfirmed==null && !Unresolved && !_lateInput)
            {
                using var read=CancellationTokenSource.CreateLinkedTokenSource(_life.Token,_clientReads.Token);
                ClayDraftEditorScopeState state;
                try { state=await draft.ReadEditorScopeAsync("main",read.Token); }
                catch (OperationCanceledException) when (read.IsCancellationRequested) { return; }
                if (!read.IsCancellationRequested && !_closing && Current(owner) && !owner.View.Modified && owner.View.Unconfirmed==null && !Unresolved && !_lateInput && draft==_draft)
                    await ClearMainAsync(draft,state.Revision,_life.Token);
                return;
            }
            var snapshot=owner.Draft;
            var issued=_draftOwner.Revision;
            var revision=await draft.SaveTypedScopeAsync("main",snapshot,_life.Token);
            if (revision>0 && Current(owner) && draft==_draft) _draftOwner.Delivered(issued);
            if (draft.IsEnabled && revision<=0) throw new InvalidOperationException("Не получена ревизия.");
        }
        catch (Exception ex)
        {
            if (Current(owner) && draft==_draft) Error("Черновик не сохранён. Проверьте подключение.",ex);
        }
    }

    // Отказ подтверждения перед отправкой останавливает DML. Остальные сохранения проходят через ту же очередь.
    private Task ProtectInputAsync(TPage owner,CancellationToken ct)
    {
        if (!Current(owner) || !_ready || _draft is not {} draft || _cleanup || _closing)
            throw new InvalidOperationException("Редактор не готов к записи.");
        if (!draft.IsEnabled) return Task.CompletedTask;
        var pending=ProtectAfterAsync(_savingDraft,draft,owner,_input,ct);
        _savingDraft=DrainAsync(pending);
        return pending;

        static async Task DrainAsync(Task pending)
        {
            try { await pending; }
            catch { /* Исключение получает отправитель команды. Следующий autosave сохраняет право на попытку. */ }
        }
    }

    private async Task ProtectAfterAsync(Task previous,ClayDraftRegistration draft,TPage owner,long input,CancellationToken ct)
    {
        await previous;
        ct.ThrowIfCancellationRequested();
        if (!Current(owner) || draft!=_draft || input!=_input) throw new OperationCanceledException();
        var before=await draft.ReadEditorScopeAsync("main",ct);
        if (!Current(owner) || draft!=_draft || input!=_input || owner.View.Unconfirmed==null)
            throw new OperationCanceledException();
        var snapshot=owner.Draft;
        // Ответ JS может потеряться уже после приёма. Само ожидание не разрешает отправку.
        _draftOwner.ExpectStorage(_draftOwner.Revision,checked(before.Revision+1));
        var revision=await draft.SaveTypedScopeAsync("main",snapshot,ct);
        var health=await draft.GetHealthAsync(ct);
        if (!Current(owner) || draft!=_draft || input!=_input || revision!=before.Revision+1 ||
            !health.Healthy || health.PersistedRevision<revision || health.Revision!=revision)
            throw new InvalidOperationException("Ввод изменился до отправки команды.");
        _transferRevision=revision;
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

    private Task PrintAsync(bool messages) => OpenPrintAsync(messages,null);
    private Task PrintTemplateAsync(ClayDocumentPrintTemplate template) => OpenPrintAsync(false,template);

    private async Task OpenPrintAsync(bool messages,ClayDocumentPrintTemplate? template)
    {
        if (_page?.View is not { Id:>0,Signs.HasForm:true } view || _working ||
            template!=null && !Options.PrintTemplates.Contains(template)) return;
        try
        {
            var page=_page;
            var zone=await DocumentTime.ClientAsync(JS,_life.Token);
            if (!Current(page) || page.View.Id!=view.Id || page.View.Unknown || !await CheckAccessAsync(page)) return;
            if (!Current(page) || page.View.Id!=view.Id || page.View.Unknown || !page.View.Signs.HasForm) return;
            var target=new Uri(Navigation.Uri);
            if (template!=null)
            {
                if (!Options.PrintTemplates.Contains(template)) return;
                target=Navigation.ToAbsoluteUri(template.RelativePath);
                if (Navigation.ToBaseRelativePath(target.AbsoluteUri)!=template.RelativePath ||
                    target.Query.Length!=0 || target.Fragment.Length!=0) return;
            }
            var url=DocumentEntry.Address(target,view.Id,true,messages,zone);
            if (!await Windows.OpenAsync(url,Options.FormKey+".print",_life.Token))
                _message="Разрешите открытие окна печати.";
        }
        catch (OperationCanceledException) when (_disposed || _page==null) { }
        catch (Exception ex) { if (_page?.View.Id==view.Id) Error("Не удалось открыть печатную форму.",ex); }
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
        Notice.Clear();
        if (failure==null) _message=message;
        else if (!ClayErrorService.IsSqlFailure(failure) && !Errors.IsCurrent(failure))
        {
            var pending=_page?.View is { Unknown:true } state ? state.Unconfirmed : null;
            Errors.ReportOperationFailure(pending!=null ? $"{pending} Не повторяйте запись до сверки." :
                message??"Операция не выполнена.",failure);
            if (pending!=null) _outcomeError=failure;
        }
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
        Errors.OnChanged-=ErrorChanged;
        // На той же странице может сразу появиться новое представление с собственной сверкой.
        ClearOwnError();
        if (_circuit!=null) _circuit.Changed-=ConnectionChanged;
        _clientReads.Cancel();
        _clientReads.Dispose();
        _life.Cancel();
        _life.Dispose();
        Unsubscribe();
        _cancel?.Close();
        if (_draft!=null) await _draft.DisposeAsync();
        if (_previousDraft!=null && _draft!=_previousDraft) await _previousDraft.DisposeAsync();
    }
}
