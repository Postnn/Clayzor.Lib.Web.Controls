using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Services;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;

namespace Clayzor.Lib.Web.Controls.Components.Documents;

public partial class ClayDocumentEditor<TPage>
{
    private bool _cleanupClose;
    private long _reading;
    private long _transferRevision;

    // Пустая строка всё ещё является защищённым черновиком. Принимаем точную ревизию
    // и открываем очищенную область заново, чтобы F5 после Apply не давал ложного предупреждения.
    private static async Task<bool> ClearMainAsync(ClayDraftRegistration draft,long revision,CancellationToken token)
    {
        if (!await draft.ReplaceEditorScopeAsync("main",revision,null,token)) return false;
        await draft.OpenScopeAsync("main",token);
        return true;
    }

    private async Task<ClayEditorState?> ReadStateAsync()
    {
        if (_page is not {} owner || _working || _closing || _disposed || _closed) return null;
        using var read=CancellationTokenSource.CreateLinkedTokenSource(_life.Token,_clientReads.Token);
        var token=read.Token;
        var state=owner.View;
        var input=_input;
        var draft=_draft;
        try
        {
            await _savingDraft.WaitAsync(token);
            var raw=draft==null ? null : await draft.ReadEditorCloseStateAsync(token);
            if (token.IsCancellationRequested || !Current(owner) || draft!=_draft || input!=_input || state.Revision!=owner.View.Revision) return null;
            var pending=raw?.HasRaw==true && draft!=null && (await draft.ReadEditorScopeAsync("main",token)).HasRaw;
            if (token.IsCancellationRequested || !Current(owner) || draft!=_draft || input!=_input || state.Revision!=owner.View.Revision) return null;
            return new(state.Modified || _lateInput || Unresolved || AwaitingRestore || pending,_generation,state.Revision,raw?.Revision,input);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (Exception ex) { if (Current(owner)) Error("Не удалось проверить текущий ввод.",ex); return null; }
    }

    private async Task RefreshAsync()
    {
        if (_page is not {} owner || _working || _disposed) return;
        try
        {
            if (!await CheckAccessAsync(owner) || Unresolved || !_ready) return;
            await owner.ValidateAsync(_events.Lifetime);
            if (!Current(owner)) return;
            _message=null;
            Notice.Add("Уведомления обновлены. Введённые данные сохранены в форме.",Severity.Info);
        }
        catch (Exception ex) { if (Current(owner)) Error("Не удалось обновить уведомления.",ex); }
    }

    private async Task ReloadAsync()
    {
        if (_page is not {} owner || _working || _disposed || !_ready || Unresolved || owner.View.Busy) return;
        var observed=await ReadStateAsync();
        if (observed==null || !Current(owner)) return;
        if (observed.Modified) { await RefreshAsync(); return; }
        await ReadFreshAsync(owner,observed,false);
    }

    private async Task ReadFreshAsync(TPage owner,ClayEditorState? state,bool resetting,bool fromOther=false)
    {
        if (!Current(owner) || _entry==null || _cleanup || _working || !_ready || Unresolved || !fromOther && owner.View.Busy) return;
        var ticket=++_reading;
        var token=_life.Token;
        try
        {
            if (!await CheckAccessAsync(owner) || ticket!=_reading) return;
            var fresh=await LoadAsync(_entry,token);
            if (!Current(owner) || ticket!=_reading || _working) return;
            var before=owner.View;
            if (fresh.View.Id!=before.Id || fresh.View.Type!=before.Type || fresh.View.Employee!=before.Employee)
            {
                await DeniedAsync(owner);
                return;
            }
            // Без снимка клиентского ввода можно сравнить версию источника, но нельзя подменять форму.
            if (state==null)
            {
                if (fromOther && !owner.SameSource(fresh)) owner.Conflict();
                return;
            }
            var current=await ReadStateAsync();
            if (!Current(owner) || ticket!=_reading || _working) return;
            if (state!=current || before.Busy || owner.View.Busy || fromOther && (current?.Modified==true || before.DescriptionEdit!=null))
            {
                if (fromOther && !owner.SameSource(fresh)) owner.Conflict();
                else _message="Пока шло чтение, ввод изменился. Проверьте данные.";
                return;
            }
            if (!_ready || Unresolved) return;
            if (_draft is {} draft && state.DraftRevision is long version &&
                !await ClearMainAsync(draft,version,token)) return;
            if (!Current(owner) || ticket!=_reading || _working || owner.View.Revision!=state.Revision || _input!=state.InputRevision) return;
            // Поздние ответы фрагментов прежнего владельца больше не принимаются.
            var old=_life;
            _life=new();
            old.Cancel();
            old.Dispose();
            Bind(fresh,_draft==null);
            if (!fromOther) Notice.Add(resetting ? "Исходные данные восстановлены." : "Документ обновлён.",Severity.Info);
        }
        catch (Exception ex)
        {
            if (!Current(owner) || token.IsCancellationRequested || ticket!=_reading) return;
            if (owner.AccessLost(ex)) { await DeniedAsync(owner); return; }
            Error("Не удалось перечитать документ. Ввод сохранён.",ex);
        }
        finally { if (!_disposed) StateHasChanged(); }
    }

    private async Task IndependentAsync(TPage owner)
    {
        if (!Current(owner)) return;
        await ChangedAsync(owner);
        if (!Current(owner) || owner.View.Id<=0) return;
        await Changes.PublishAsync(owner.View.Type,owner.View.Id,_subscription);
    }

    private async Task ReceiveAsync(TPage owner)
    {
        if (!Current(owner) || owner.View.Unknown) return;
        if (_working || _closing || _cleanup) { _external=true; return; }
        var connection=_clientReads;
        var state=await ReadStateAsync();
        if (connection!=_clientReads || !Current(owner)) return;
        if (_working || _closing || _cleanup) { _external=true; return; }
        await ReadFreshAsync(owner,state,false,true);
    }

    private Task CommitAsync(bool close) => ExecuteAsync(new(close ? ClayDocumentCommand.Ok : ClayDocumentCommand.Apply));

    private async Task ExecuteAsync(ClayDocumentAction action)
    {
        if (_page is not {} owner || !_ready || Unresolved || _draft==null || _working || _closing || _cleanup || _disposed ||
            owner.View is { Busy:true } or { Blocked:true } || action.Command==ClayDocumentCommand.DeleteForm && !Options.ShowDelete)
            return;
        var initial=owner.View;
        var input=_input;
        var token=_events.Lifetime;
        var draft=_draft;
        using var preparation=CancellationTokenSource.CreateLinkedTokenSource(token,_clientReads.Token);
        var started=false;
        _working=true;
        _message=null;
        ++_reading;
        var changed=false;
        try
        {
            // Субъект может смениться без разрыва соединения. До диалогов и команд нужна
            // актуальная проверка, а после ожидания — всё тот же владелец и тот же ввод.
            if (!await CheckAccessAsync(owner) || draft!=_draft || token.IsCancellationRequested ||
                initial.Revision!=owner.View.Revision || input!=_input || owner.View.Blocked) return;
            var readToken=preparation.Token;
            await _savingDraft.WaitAsync(readToken);
            await draft.EnsureScopesCanBeAcceptedAsync(["main"],readToken);
            var baseline=await draft.ReadEditorCloseStateAsync(readToken);
            if (!Current(owner) || initial.Revision!=owner.View.Revision || input!=_input) return;
            _transferRevision=baseline.Revision;
            var zone=action.Command==ClayDocumentCommand.Revoke ? await DocumentTime.ClientAsync(JS,readToken) : null;
            readToken.ThrowIfCancellationRequested();
            if (!Current(owner) || initial.Revision!=owner.View.Revision || input!=_input) return;
            // После передачи команды действуют только срок жизни редактора и обычная защита неизвестного исхода.
            started=true;
            var result=await owner.ExecuteAsync(action,new ClayDocumentQuestions(Dialogs,initial.Id>0,async key=>
            {
                if (!Current(owner) || owner.View.Id!=key) throw new OperationCanceledException();
                await AdoptAddressAsync(owner,owner.View);
                if (Current(owner)) StateHasChanged();
                if (_cleanup) throw new InvalidOperationException("Продолжение после ошибки черновика запрещено.");
            },open=>{ if (Current(owner)) SetModal(open); },zone),token);
            if (!Current(owner)) return;
            if (owner.AccessLost(result.Failure)) { await DeniedAsync(owner); return; }
            var accepted=owner.View;
            changed=result.Changed;
            // Защитный конфликт сам повышает ревизию. После подтверждённого сохранения
            // без новых правок «Обновить» должно перечитать права и ту же карточку.
            var late=_input!=input || !accepted.Conflicted && accepted.Revision!=initial.Revision;
            if (accepted.Id>0 && accepted.Id!=_entry?.Id)
            {
                await AdoptAddressAsync(owner,accepted);
                if (!Current(owner)) return;
            }
            if (changed && accepted.Id>0)
            {
                await Changes.PublishAsync(accepted.Type,accepted.Id,_subscription);
                if (Current(owner) && Options.NotifyOwnerAsync is {} notify)
                {
                    bool acknowledged;
                    try { acknowledged=await notify(token); }
                    catch (Exception) { acknowledged=false; }
                    if (!Current(owner)) return;
                    if (!acknowledged)
                    {
                        Notice.Add("Изменения сохранены. Обновите список в исходном окне.",Severity.Warning);
                        if (action.Command==ClayDocumentCommand.Ok) return;
                    }
                }
            }
            if (!Current(owner)) return;
            if (result.Failure!=null) Error(result.Message,result.Failure);
            else if (!result.Completed && result.Message!=null) Notice.Clear();
            if (!result.Completed || owner.View.Modified || late || _input!=input)
            {
                if (changed && (_input!=input || late) && !owner.View.Modified) _lateInput=true;
                await ChangedAsync(owner);
                if (!Current(owner)) return;
                var inBar=result.Failure!=null && Errors.IsCurrent(result.Failure);
                _message=owner.View.Unknown || inBar ? null : result.Message;
                if (_message==null && _lateInput) _message="После сохранения поступил новый ввод. Проверьте поля.";
                if (owner.View.FirstProblem is { } path)
                    await JS.InvokeVoidAsync("clayDialogResult.focus",token,path);
                return;
            }
            if (_cleanup || _draft==null) return;
            if (action.Command is ClayDocumentCommand.Ok or ClayDocumentCommand.DeleteForm)
            {
                var closing=await _draft!.ReadEditorCloseStateAsync(token);
                if (!Current(owner) || _input!=input || owner.View.Modified ||
                    draft==_draft && closing.Revision!=_transferRevision) return;
                await CloseAsync(owner,closing.Revision);
                return;
            }
            if (action.Command==ClayDocumentCommand.Description)
            {
                if (draft==_draft && !await ClearMainAsync(draft,_transferRevision,token)) return;
                ClearOwnError();
                Notice.Add("Описание сохранено.",Severity.Success);
                return;
            }
            var acceptedDraft=await _draft!.ReadEditorCloseStateAsync(token);
            if (!Current(owner) || owner.View.Modified || _input!=input ||
                draft==_draft && acceptedDraft.Revision!=_transferRevision) return;
            var fresh=await LoadAsync(_entry!,token);
            if (!Current(owner) || _input!=input || owner.View.Modified) return;
            if (accepted.Id!=fresh.View.Id || accepted.Employee!=fresh.View.Employee || accepted.Type!=fresh.View.Type)
            {
                await DeniedAsync(owner);
                return;
            }
            if (!await ClearMainAsync(_draft,acceptedDraft.Revision,token) ||
                !Current(owner) || _input!=input || owner.View.Modified) return;
            _working=false;
            Bind(fresh,false);
            Notice.Add(result.Message??(action.Command switch
            {
                ClayDocumentCommand.Sign=>"Подпись добавлена.",
                ClayDocumentCommand.Finish=>"Работа с документом завершена.",
                ClayDocumentCommand.Revoke=>"Подпись снята.",
                _=>"Документ сохранён."
            }),result.Failure!=null ? Severity.Warning : Severity.Success);
        }
        catch (OperationCanceledException) when (!started && preparation.IsCancellationRequested)
        {
            if (Current(owner) && !token.IsCancellationRequested)
                _message="Соединение прервалось до отправки команды. Проверьте ввод.";
        }
        catch (Exception ex)
        {
            if (!Current(owner)) return;
            if (owner.AccessLost(ex)) { await DeniedAsync(owner); return; }
            if (changed && !_cleanup) owner.ReadFailed();
            Error(changed ? "Запись выполнена. Не удалось завершить обновление формы." : "Не удалось выполнить команду.",ex);
        }
        finally
        {
            if (Current(owner) || _page==null || _closed) _working=false;
            if (!_disposed && !_closed)
            {
                StateHasChanged();
            }
        }
    }

    private async Task AdoptAddressAsync(TPage owner,ClayDocumentView accepted)
    {
        _entry=new(accepted.Id,false);
        var address=DocumentEntry.Address(new(Navigation.Uri),accepted.Id);
        _ownAddress=address;
        Unsubscribe();
        _subscription=Changes.Subscribe(accepted.Type,accepted.Id,()=>RequestRefreshAsync(owner));
        Navigation.NavigateTo(address,replace:true);
        await TransferAsync(owner);
    }

    private async Task TransferAsync(TPage owner)
    {
        _ready=false;
        try
        {
            await _savingDraft;
            // Оставляем исходную регистрацию до получения подтверждения, что новая приняла остаток ввода.
            _previousDraft??=_draft;
            if (_draft==_previousDraft)
            {
                await RegisterAsync(owner);
                if (!Current(owner)) return;
                if (!_ready || _draft==null || _draft==_previousDraft)
                    throw new InvalidOperationException("Не завершён перенос черновика.");
            }
            var transferred=owner.View.Revision;
            if (_draft!=null)
            {
                if (_draft.IsEnabled && (owner.View.Modified || _lateInput))
                {
                    var snapshot=owner.Draft;
                    var issued=_draftOwner.Revision;
                    var revision=await _draft.SaveTypedScopeAsync("main",snapshot,_events.Lifetime);
                    if (revision>0 && Current(owner)) _draftOwner.Delivered(issued);
                    if (revision<=0) throw new InvalidOperationException("Нет подтверждения переноса ввода.");
                }
                await _draft.EnsureCommandAllowedAsync(_events.Lifetime);
            }
            if (_previousDraft is {} old)
            {
                if (!Current(owner)) return;
                if (transferred!=owner.View.Revision || !await old.CloseRamIfRevisionAsync(_transferRevision))
                    throw new InvalidOperationException("Ввод изменился во время переноса.");
                _previousDraft=null;
            }
            _ready=true;
        }
        catch (Exception ex)
        {
            _cleanup=true;
            _cleanupClose=false;
            _ready=false;
            if (Current(owner)) Error("Получен постоянный номер. Завершите перенос черновика без повторной записи.",ex);
        }
    }

    private async Task<ClayEditorCancelChoice> AskCancelAsync(TPage owner,ClayEditorState state)
    {
        if (!Unresolved && !AwaitingRestore && !state.Modified && !owner.View.Busy) return ClayEditorCancelChoice.CloseWithoutSaving;
        if (_cancel!=null) return ClayEditorCancelChoice.Continue;
        var parameters=new DialogParameters { [nameof(ClayEditorCancelDialog.AllowReset)]=!Unresolved && _ready };
        if (owner.View.Id==0) parameters[nameof(ClayEditorCancelDialog.ResetText)]="Вернуть исходные значения";
        if (Unresolved || owner.View.IndependentChanges)
            parameters[nameof(ClayEditorCancelDialog.Message)]=Unresolved ?
                "Исход записи неизвестен. Закрытие удалит местный ввод, но не отменит операцию в базе." :
                "Уже сохранённые связанные записи останутся в базе. Что сделать с несохранённым вводом?";
        var focus=_focus;
        var request=focus==null ? null : await focus.CaptureDialogReturnAsync();
        SetModal(true);
        try
        {
            _cancel=await Dialogs.ShowExAsync<ClayEditorCancelDialog>("Отмена изменений",parameters,
                ClayDocumentQuestions.Options(editorCancel:true));
            if (!Current(owner)) { _cancel.Close(); return ClayEditorCancelChoice.Continue; }
            if (await _cancel.Result is { Canceled:false,Data:ClayEditorCancelChoice chosen } && Current(owner) &&
                state==await ReadStateAsync()) return chosen;
            return ClayEditorCancelChoice.Continue;
        }
        finally
        {
            _cancel=null;
            SetModal(false);
            if (request!=null && Current(owner)) await focus!.RestoreDialogReturnAsync(request.Value);
        }
    }

    private async Task CancelAsync()
    {
        if (_working || _cleanup || _page is not {} owner || owner.View.Busy || await ReadStateAsync() is not {} state) return;
        var choice=await AskCancelAsync(owner,state);
        if (!Current(owner)) return;
        if (choice==ClayEditorCancelChoice.ResetAndStay) await ReadFreshAsync(owner,state,true);
        else if (choice==ClayEditorCancelChoice.CloseWithoutSaving) await CloseAsync(owner,state.DraftRevision);
    }

    private async Task BeforeNavigationAsync(LocationChangingContext context)
    {
        if (!_closed && !_disposed && _page==null && Unresolved) { context.PreventNavigation(); return; }
        if (_closed || _disposed || context.TargetLocation==_ownAddress || context.TargetLocation==_address || _page==null) return;
        var owner=_page;
        if (_working || _closing || _cleanup || owner.View.Busy || await ReadStateAsync() is not {} state)
        {
            context.PreventNavigation();
            return;
        }
        var choice=await AskCancelAsync(owner,state);
        if (choice!=ClayEditorCancelChoice.CloseWithoutSaving || context.CancellationToken.IsCancellationRequested ||
            !Current(owner) || !await ReleaseForCloseAsync(owner,state.DraftRevision))
        {
            context.PreventNavigation();
            if (choice==ClayEditorCancelChoice.ResetAndStay && Current(owner)) await ReadFreshAsync(owner,state,true);
        }
    }

    private async Task<bool> ReleaseForCloseAsync(TPage owner,long? revision)
    {
        if (!Current(owner)) return false;
        _closing=true;
        try
        {
            await _savingDraft;
            if (!Current(owner) || _draft==null && (Unresolved || AwaitingRestore)) return false;
            if (_draft is {} draft)
            {
                if (revision==null || !await draft.CloseRamIfRevisionAsync(revision.Value))
                {
                    _message="Ввод изменился. Проверьте данные перед закрытием.";
                    return false;
                }
                _draft=null;
            }
            _draftOwner.Forget();
            _ready=false;
            _cleanup=false;
            return true;
        }
        catch (Exception ex)
        {
            _cleanup=_cleanupClose=true;
            _ready=false;
            if (Current(owner)) Error("Не удалось очистить черновик. Повторите только очистку.",ex);
            return false;
        }
        finally { _closing=false; }
    }

    private async Task CloseAsync(TPage owner,long? revision)
    {
        if (!await ReleaseForCloseAsync(owner,revision)) return;
        _closed=_finish=true;
        Unsubscribe();
        StateHasChanged();
    }

    private async Task RetryCleanupAsync()
    {
        if (_page is not {} model || !_cleanup || _working) return;
        _cleanup=false;
        if (_cleanupClose) await CancelAsync();
        else
        {
            if (_previousDraft!=null) _transferRevision=(await _previousDraft.ReadEditorCloseStateAsync()).Revision;
            await TransferAsync(model);
            if (!_cleanup) { _message=null; ClearOwnError(); }
        }
    }
}
