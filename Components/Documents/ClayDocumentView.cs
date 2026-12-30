using System.Collections.Immutable;
using Clayzor.Lib.Web.Controls.Components.Form;
using Clayzor.Lib.Web.Controls.Components.Presence;

namespace Clayzor.Lib.Web.Controls.Components.Documents;

/// <summary>Зарегистрированный типом локальный бланк сохранённой ЭФ.</summary>
public sealed record ClayDocumentPrintTemplate(string Caption,string RelativePath);

/// <summary>Настройки самостоятельной веб-формы документа.</summary>
public sealed class ClayDocumentEditorOptions
{
    /// <summary>Размещение подписей общих реквизитов документа.</summary>
    public ClayLabelPlacement HeaderLabelPlacement { get; set; } = ClayLabelPlacement.Above;
    /// <summary>Скрыть панель подписей во встроенном режиме. Допуск команды отдельно проверяет сессия.</summary>
    public bool HideSignaturePanel { get; set; }
    /// <summary>Команду удаления включает явно только поддерживающая её форма.</summary>
    public bool ShowDelete { get; set; }
    /// <summary>Стабильный ключ формы для её собственных черновиков.</summary>
    public string FormKey { get; set; } = "document";
    /// <summary>Заголовок на время первичной загрузки.</summary>
    public string Title { get; set; } = "Документ";
    /// <summary>Разрешённые бизнес-формой поля для входного основания.</summary>
    public IReadOnlyCollection<int> BasisFields { get; set; } = [];
    /// <summary>Перечитать данные владельца окна после подтверждённого изменения. Отказ доставки не отменяет запись.</summary>
    public Func<CancellationToken,Task<bool>>? NotifyOwnerAsync { get; set; }
    /// <summary>Дополнительные бланки в стандартном меню печати. По умолчанию доступны только две основные команды.</summary>
    public IReadOnlyList<ClayDocumentPrintTemplate> PrintTemplates { get; set; } = [];
}

/// <summary>Строка общего элемента отображения подписей без ссылки на хранилище.</summary>
public sealed record ClaySignatureRow(int Id,int Actor,int EmployeeFor,DateTime AtUtc,string Text,string ActorName,
    string ForName,bool Removable,string? Kind=null,string? RevokeDenial=null)
{
    /// <summary>Отображать обоих участников.</summary>
    public bool IsDelegated => EmployeeFor!=Actor;
}

/// <summary>Готовое состояние панели. Доступность предоставляет владелец, а не компонент.</summary>
public sealed record ClaySignaturePanel(ImmutableArray<ClaySignatureRow> History,bool CanSign,bool CanFinish,
    bool Signed,bool Finished,bool HasForm,bool NoRepresentatives,bool Modified,bool Blocked,
    string? SignDenial=null,string? FinishDenial=null);

/// <summary>Строка выбора представляемого сотрудника.</summary>
public sealed record ClaySigner(int Id,string Name);

/// <summary>Значения одного реквизита для осознанного выбора до записи в существующую карточку.</summary>
public sealed record ClayDocumentDifference(int Id,string Field,string Entered,string Archived,bool MayTransfer);

/// <summary>Доступный вариант для диалога похожих документов.</summary>
public sealed record ClaySimilarCard(int Id,string Caption,bool CanAttach);

/// <summary>Запрошенное действие самостоятельной формы.</summary>
public enum ClayDocumentCommand
{
    /// <summary>Сохранить с закрытием.</summary>
    Ok,
    /// <summary>Применить.</summary>
    Apply,
    /// <summary>Добавить ЭФ.</summary>
    Attach,
    /// <summary>Подписать.</summary>
    Sign,
    /// <summary>Завершить.</summary>
    Finish,
    /// <summary>Снять подпись.</summary>
    Revoke,
    /// <summary>Удалить ЭФ.</summary>
    DeleteForm,
    /// <summary>Принять самостоятельное описание.</summary>
    Description
}

/// <summary>Одно событие UI.</summary>
public sealed record ClayDocumentAction(ClayDocumentCommand Command,int? SignatureId=null);

/// <summary>Исход для интерфейса. Незавершённое продолжение не является успехом.</summary>
public sealed record ClayDocumentResult(bool Completed,bool Changed,string? Message=null,Exception? Failure=null);

/// <summary>Редактируемое представление шапки без информации о SQL-слотах и ролях.</summary>
public sealed record ClayDocumentHeader(DateOnly Date,string Name,string Number,string Description,
    bool ShowName,bool EditDate,bool EditNumber,bool CanGenerate,bool Generating,bool AllowWithout,bool Without);

/// <summary>Состояние экрана и стандартных команд.</summary>
public sealed record ClayDocumentView(int Type,int Id,int Employee,string Title,ClayDocumentHeader Header,
    ClayDocumentHeader Original,ClaySignaturePanel Signs,ClayChangeInfo? Audit,long Revision,
    bool Modified,bool Editable,bool Busy,bool Blocked,bool Unknown,bool Conflicted,bool ReadFailed,
    bool CanAttach,bool CanDelete,bool IndependentChanges,bool EditDescription,string? DescriptionEdit,
    bool Pending,string? Validation,bool SupportsAutomaticDescription=false,bool ManualDescription=false,string? FirstProblem=null,string? Unconfirmed=null,bool DescriptionLocked=false);

/// <summary>События из предметных фрагментов в общую оболочку.</summary>
public sealed record ClayDocumentEvents(Func<Task> Changed,Func<Task> IndependentlySaved,Action<string?,Exception?> Error,
    CancellationToken Lifetime,Clayzor.Lib.Web.Controls.Services.ClayDraftRegistration? Draft=null,string? PortalClass=null,Action<bool>? Modal=null)
{
    internal Func<long,string[],Task>? Reconcile { get; init; }
    internal Func<long?>? CurrentInput { get; init; }

    /// <summary>До вопроса о замене значений фиксирует границу ввода этого редактора.</summary>
    public async Task<long?> InputRevisionAsync()
    {
        if (Lifetime.IsCancellationRequested) return null;
        if (Draft is not {IsEnabled:true} draft || Reconcile==null) return 0;
        if (CurrentInput?.Invoke() is not long before) return null;
        try
        {
            var state=await draft.ReadEditorScopeAsync("main",Lifetime);
            return CurrentInput()==before ? state.Revision : null;
        }
        catch (Exception ex)
        {
            if (!Lifetime.IsCancellationRequested) Error("Не удалось проверить ввод перед заменой.",ex);
            return null;
        }
    }

    /// <summary>Сохраняет модель без заменённого ввода указанных уникальных DraftKey до согласованной ревизии включительно.</summary>
    public Task ReconcileAsync(long? through,params string[] draftKeys) =>
        through!=null && Draft is {IsEnabled:true} && draftKeys.Length>0 && Reconcile!=null ? Reconcile(through.Value,draftKeys) : Changed();
}

/// <summary>Идентичность и последняя ревизия ввода только живого редактора. Не разделяется между вкладками.</summary>
public sealed class ClayDocumentDraftOwner
{
    /// <summary>Совпадает с экземпляром RAM-регистрации DR-01.</summary>
    public Guid Instance { get; }=Guid.NewGuid();
    private long _revision;
    private readonly Lock _gate=new();
    /// <summary>Верхняя граница выдачи, независимая от ревизии хранения в браузере.</summary>
    public long Revision { get { lock (_gate) return _revision; } }

    private string? _issued;
    private string? _protected;
    private long? _expectedStorageRevision;
    private (string Text,long Stored)? _completed;

    internal void ExpectStorage(long expected,long stored)
    {
        lock (_gate) if (expected==_revision && _issued!=null) _expectedStorageRevision=stored;
    }

    /// <summary>Запомнить точный снимок завершённой попытки подписи, включая отказ до отправки.</summary>
    public void FinishSignature(long expected)
    {
        lock (_gate)
        {
            if (expected!=_revision) return;
            if (_expectedStorageRevision is long stored && _issued!=null)
                _completed=(_issued,stored);
            _protected=_issued=null;
            _expectedStorageRevision=null;
        }
    }

    internal long? FinishedRevision(string? text)
    {
        lock (_gate) return _completed is {} done && done.Text==text ? done.Stored : null;
    }

    /// <summary>Последний доставленный снимок незавершённой операции только этой живой области.</summary>
    public string? ProtectedInput { get { lock (_gate) return _protected; } }

    /// <summary>Формирование значения не подтверждает доставку. Обычный черновик не удерживается.</summary>
    public void Issue(long revision,string? pending)
    {
        lock (_gate)
        {
            if (revision!=_revision) throw new InvalidOperationException("Снимок устарел.");
            _issued=pending;
        }
    }

    /// <summary>Ответ учитывается только для последней выдачи. Номер регистрации JS здесь не используется.</summary>
    public void Delivered(long revision)
    {
        lock (_gate) if (revision==_revision && _issued!=null) _protected=_issued;
    }

    /// <summary>При потере ответа браузер может вернуть только точный выданный либо подтверждённый текст.</summary>
    public bool MatchesProtected(string text,long revision)
    {
        lock (_gate) return text==_protected || revision==_revision && text==_issued;
    }

    /// <summary>При нескольких обрывах выбирает доверенную защиту вместо неизвестной промежуточной версии.</summary>
    public string? ForRestore(string? received)
    {
        lock (_gate) return received!=null && received==_issued ? received : _protected??received;
    }

    /// <summary>Завершение определённой операции или отзыв доступа аннулирует оба текста.</summary>
    public void Forget(long? expected=null)
    {
        lock (_gate)
        {
            if (expected!=null && expected!=_revision) return;
            _completed=null;
            _expectedStorageRevision=null;
            _protected=_issued=null;
        }
    }

    /// <summary>Поздний ответ прежней страницы не должен вытеснить уже защищённую отправку.</summary>
    public bool TryAdvance(long current)
    {
        lock (_gate)
        {
            if (_revision!=current) return false;
            _revision=checked(current+1);
            _completed=null;
            _expectedStorageRevision=null;
            _issued=null;
            return true;
        }
    }
}

/// <summary>Контракт презентации для подключения нового экрана без ссылок на типы приложения.</summary>
public interface IClayDocumentPage
{
    /// <summary>Состояние команд и полей, построенное владельцем.</summary>
    ClayDocumentView View { get; }
    /// <summary>Данные для подтверждения доступа к присутствию.</summary>
    ClayPresenceTarget? Presence { get; }
    /// <summary>Снимок пользовательского ввода. Не включает права, решения и историю.</summary>
    string Draft { get; }
    /// <summary>Локальные значения для визуальной сверки при неизвестном результате записи.</summary>
    IEnumerable<string> UnconfirmedInput { get; }

    /// <summary>Связывает ввод с конкретным экземпляром и подтверждением сохранности непосредственно перед командой.</summary>
    void AttachDraft(ClayDocumentDraftOwner owner,Func<CancellationToken,Task> protect);

    /// <summary>Проверяет доступ к прежней цели без принятия новой модели.</summary>
    Task<bool> CheckAccessAsync(CancellationToken ct);

    /// <summary>Причина ошибки указывает именно на смену субъекта или потерю чтения.</summary>
    bool AccessLost(Exception? error);

    /// <summary>Запрет действий старой модели при снятии с экрана.</summary>
    void RevokeAccess();

    /// <summary>Применяет ранее сохранённый ввод после подтверждения доступа.</summary>
    Task RestoreAsync(string draft,CancellationToken ct);
    /// <summary>Принимает редактируемые поля заголовка.</summary>
    Task HeaderAsync(ClayDocumentHeader header,CancellationToken ct);
    /// <summary>Принять или снять признак незавершённого ввода по ключу поля.</summary>
    void Raw(string path,string? text);
    /// <summary>Возврат к описанию по данным формы.</summary>
    void AutomaticDescription();
    /// <summary>Сравнение с перечитанным состоянием в другом окне.</summary>
    bool SameSource(IClayDocumentPage fresh);
    /// <summary>Редактор самостоятельного описания. Null — отмена.</summary>
    void Description(string? text);
    /// <summary>Проверить поля без перезагрузки.</summary>
    Task ValidateAsync(CancellationToken ct);
    /// <summary>Команда и её независимый результат.</summary>
    Task<ClayDocumentResult> ExecuteAsync(ClayDocumentAction action,ClayDocumentQuestions questions,CancellationToken ct);
    /// <summary>Защищает локальный ввод при внешнем изменении.</summary>
    void Conflict();
    /// <summary>Блокирует повтор подтверждённой команды до успешного чтения.</summary>
    void ReadFailed();
}

/// <summary>Печатная строка сообщения без активного содержимого.</summary>
public sealed record ClayPrintedMessage(string Sender,string Recipients,string Text,DateTime? SentUtc);
