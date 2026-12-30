using System.Collections.Immutable;
using MudBlazor;
using MudBlazor.Extensions;
using MudBlazor.Extensions.Options;

namespace Clayzor.Lib.Web.Controls.Components.Documents;

/// <summary>Только визуальные решения. Подтверждение не выдаёт прав и не вызывает запись.</summary>
public sealed class ClayDocumentQuestions(IDialogService dialogs,bool editing,Func<int,Task>? keyAccepted=null,Action<bool>? modal=null,TimeZoneInfo? zone=null)
{
    /// <summary>Момент подтверждаемого события в той же зоне, что и история.</summary>
    public string EventTime(DateTime utc) => DocumentTime.Display(utc,zone);

    /// <summary>Общие параметры диалогов документа. При отключённой анимации не оставлять
    /// запоздалый проход MudEx по полям автофокуса после возврата в форму.</summary>
    public static DialogOptionsEx Options(bool closeButton=true,bool editorCancel=false) => new()
    {
        DragMode=MudDialogDragMode.Simple,CloseOnEscapeKey=true,BackdropClick=false,
        CloseButton=closeButton,FullWidth=!editorCancel,MaxWidth=MaxWidth.Small,
        BackgroundClass=editorCancel ? "clay-editor-backdrop" : null,
        // При KeepRelations MudEx 9.4.1 подключает ResizeObserver даже при Resizeable=false.
        // Отложенный OnResized закрытого вопроса мог отправиться после отключения Blazor.
        KeepRelations=false,Resizeable=false,KeepMaxSizeConstraints=true,
        DialogAppearance=new MudBlazor.Extensions.Core.MudExAppearance
            {Class="clay-document-dialog clay-dialog--narrow",KeepExisting=true},
        Animations=[],AnimationDuration=TimeSpan.Zero,AnimateClose=false
    };

    /// <summary>Переход на постоянный ключ после подтверждённой записи, до независимых запросов.</summary>
    public Func<int,Task>? KeyAccepted { get; }=keyAccepted;

    /// <summary>Подтверждение отдельной команды. Первоначальный фокус на отмене.</summary>
    public async Task<bool> ConfirmAsync(string title,string text,CancellationToken ct)
    {
        modal?.Invoke(true);
        try
        {
            var dialog=await dialogs.ShowExAsync<ConfirmDialog>(title,new DialogParameters
            {
                [nameof(ConfirmDialog.Title)]=title,[nameof(ConfirmDialog.Message)]=text
            },Options(closeButton:false));
            using var cancel=ct.Register(()=>dialog.Close(DialogResult.Cancel()));
            return await dialog.Result is { Canceled:false,Data:true } && !ct.IsCancellationRequested;
        }
        finally { modal?.Invoke(false); }
    }

    /// <summary>Выбор значения действующей карточки или собственного ввода до подтверждения присоединения.</summary>
    public async Task<bool?> ChooseValueAsync(ClayDocumentDifference difference,CancellationToken ct)
    {
        var selected=await AskAsync(new DialogParameters { [nameof(ClayDocumentChoiceDialog.Difference)]=difference },ct);
        return selected switch { 0=>false, 1 when difference.MayTransfer=>true, _=>null };
    }

    /// <summary>Показывает только переданных кандидатов, сохраняя различие между отменой и созданием.</summary>
    public Task<int?> SimilarAsync(ImmutableArray<ClaySimilarCard> candidates,CancellationToken ct) =>
        AskAsync(new DialogParameters { [nameof(ClayDocumentChoiceDialog.Candidates)]=candidates,
            [nameof(ClayDocumentChoiceDialog.Editing)]=editing },ct);

    /// <summary>Показывает явный выбор сотрудника, в том числе единственного другого сотрудника.</summary>
    public Task<int?> SignerAsync(ImmutableArray<ClaySigner> signers,CancellationToken ct) =>
        AskAsync(new DialogParameters { [nameof(ClayDocumentChoiceDialog.Representatives)]=signers },ct);

    private async Task<int?> AskAsync(DialogParameters parameters,CancellationToken ct)
    {
        modal?.Invoke(true);
        try
        {
            var dialog=await dialogs.ShowExAsync<ClayDocumentChoiceDialog>("Подтверждение",parameters,
                Options());
            using var cancel=ct.Register(()=>dialog.Close(DialogResult.Cancel()));
            return await dialog.Result is { Canceled:false,Data:int key } && !ct.IsCancellationRequested ? key : null;
        }
        finally { modal?.Invoke(false); }
    }
}
