using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;

namespace Clayzor.Lib.Web.Controls.Components.Form;

/// <summary>Общий календарь с подтверждением даты, клавиатурной навигацией и сокращённым вводом.</summary>
public sealed class ClayConfirmedDateInput : MudDatePicker
{
    private const string FocusModule = "./_content/Clayzor/js/clayEditorFocus.js";
    private readonly string _calendarId = $"clay-calendar-{Guid.NewGuid():N}";
    private DateTime? _keyboardDay;
    private ClayPopupPickerFocus<DateTime>? _ownPopupFocus;

    [Inject] private IJSRuntime JS { get; set; } = null!;

    /// <summary>Дата после завершения штатного подтверждения.</summary>
    [Parameter] public EventCallback<DateTime?> Submitted { get; set; }

    /// <summary>Завершает переход из календаря, когда контрол используется напрямую в фильтре.</summary>
    [Parameter] public bool OwnPopupFocus { get; set; }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        _ownPopupFocus = new(JS);
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (OwnPopupFocus && _ownPopupFocus is not null)
        {
            UserAttributes = UserAttributes is null ? new() : new(UserAttributes);
            UserAttributes["data-clay-picker-key"] = _ownPopupFocus.Key;
            UserAttributes["data-clay-picker-kind"] = "date";
        }
        base.OnParametersSet();
    }

    /// <inheritdoc />
    protected override Task OnOpenedAsync()
    {
        if (OwnPopupFocus) _ownPopupFocus?.Opened();
        return base.OnOpenedAsync();
    }

    /// <inheritdoc />
    protected override IConverter<DateTime?, string?> GetDefaultConverter() => new DateTextConverter(this);

    /// <inheritdoc />
    protected override async Task StringValueChangedAsync(string? value)
    {
        Touched = true;
        var date = ConvertGet(value);
        if (ConversionError)
        {
            // An invalid edit is not equivalent to clearing the previously accepted date.
            await BeginValidateAsync();
            return;
        }

        await SetDateAsync(date, updateValue: false, forceUpdate: true);
        await SetTextAsync(ConvertSet(Date), false);
        await BeginValidateAsync();
    }

    /// <inheritdoc />
    protected override async Task OnHandleKeyDownAsync(KeyboardEventArgs args)
    {
        if (GetDisabledState() || GetReadOnlyState())
            return;

        if (Open && CurrentView == OpenTo.Date && !args.AltKey && !args.CtrlKey && !args.MetaKey && !args.ShiftKey)
        {
            if (IsMoveKey(args.Key))
            {
                MoveKeyboardCursor(args.Key);
                return;
            }

            if (args.Key is "Enter" or "NumpadEnter" && _keyboardDay is { } day)
            {
                if (CanChoose(day))
                    await OnDayClickedAsync(day);
                return;
            }
        }

        if (!Open && Editable && args.Key is "Enter" or "NumpadEnter" && !args.CtrlKey && !args.AltKey && !args.MetaKey && !args.ShiftKey &&
            await ClayEditorFocusClient.TryCommitTextByIdAsync(JS, InputId, Text, raw => SetTextAsync(raw, true),
                () => Date is not null && !HasErrors && !GetDisabledState() && !GetReadOnlyState()))
            return;

        await base.OnHandleKeyDownAsync(args);
    }

    /// <inheritdoc />
    protected override RenderFragment PickerContent => builder =>
    {
        builder.OpenElement(0, "div");
        builder.AddAttribute(1, "id", _calendarId);
        builder.AddAttribute(2, "class", "clay-date-keyboard-calendar");
        builder.AddAttribute(3, "onkeydown", EventCallback.Factory.Create<KeyboardEventArgs>(this, OnCalendarKeyDownAsync));
        builder.AddContent(4, base.PickerContent);
        builder.CloseElement();
    };

    private static bool IsMoveKey(string? key) =>
        key is "ArrowLeft" or "ArrowRight" or "ArrowUp" or "ArrowDown" or "PageUp" or "PageDown";

    private async Task OnCalendarKeyDownAsync(KeyboardEventArgs args)
    {
        if (!Open || GetDisabledState() || GetReadOnlyState() || args.AltKey || args.CtrlKey || args.MetaKey || args.ShiftKey)
            return;
        if (args.Key == "Escape")
        {
            await CloseAsync(false);
            await FocusAsync();
            return;
        }
        if (CurrentView != OpenTo.Date || !IsMoveKey(args.Key))
            return;

        // A user may reach an actual day button with Tab. Start at that day, not
        // at MudBlazor's internal highlight, which only tracks its input handler.
        await using var module = await JS.InvokeAsync<IJSObjectReference>("import", FocusModule);
        if (module is null)
            return;
        var focusedDay = await module.InvokeAsync<string?>("readFocusedCalendarDay", _calendarId);
        if (!DateTime.TryParseExact(focusedDay, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return;
        HighlightedDate = day;
        MoveKeyboardCursor(args.Key);
        await FocusAsync();
    }

    private void MoveKeyboardCursor(string key)
    {
        var month = GetMonthStart(0);
        var monthEnd = GetMonthEnd(0);
        var candidate = HighlightedDate?.Date;
        var start = candidate is { } current &&
            (current - month).TotalDays >= -6 && (current - monthEnd).TotalDays <= 6 ? current : month;
        DateTime day;
        try
        {
            day = key switch
            {
                "PageUp" => start.AddMonths(-1),
                "PageDown" => start.AddMonths(1),
                "ArrowLeft" => start.AddDays(-1),
                "ArrowRight" => start.AddDays(1),
                "ArrowUp" => start.AddDays(-7),
                _ => start.AddDays(7)
            };
        }
        catch (ArgumentOutOfRangeException)
        {
            return;
        }

        if (!CanChoose(day))
            return;

        _keyboardDay = HighlightedDate = day;
        if (day < month || day > monthEnd)
            PickerMonth = new DateTime(day.Year, day.Month, 1);
        StateHasChanged();
    }

    private bool CanChoose(DateTime date) =>
        (!FixYear.HasValue || date.Year == FixYear) &&
        (!FixMonth.HasValue || date.Month == FixMonth) &&
        (!FixDay.HasValue || date.Day == FixDay) &&
        !IsDayDisabled(date);

    /// <inheritdoc />
    protected override string GetDayClasses(int month, DateTime day) =>
        base.GetDayClasses(month, day) + " clay-calendar-day-" + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) +
        (_keyboardDay == day && !IsAdjacentMonthDay(month, day) ? " clay-date-keyboard-day" : "");

    /// <inheritdoc />
    protected override async Task OnClosedAsync()
    {
        _keyboardDay = null;
        HighlightedDate = Date;
        await base.OnClosedAsync();
        if (OwnPopupFocus && _ownPopupFocus is not null)
            await _ownPopupFocus.ClosedAsync(Date, !HasErrors);
    }

    /// <inheritdoc />
    protected override async Task SubmitAsync()
    {
        await base.SubmitAsync();
        await Submitted.InvokeAsync(Date);
        if (OwnPopupFocus && _ownPopupFocus is not null)
            await _ownPopupFocus.SubmittedAsync(Date);
    }

    /// <inheritdoc />
    protected override async ValueTask DisposeAsyncCore()
    {
        if (_ownPopupFocus is not null)
            await _ownPopupFocus.DisposeAsync();
        await base.DisposeAsyncCore();
    }

    private sealed class DateTextConverter(ClayConfirmedDateInput picker) : IReversibleConverter<DateTime?, string?>
    {
        public string? Convert(DateTime? value) => value?.ToString(picker.GetFormat(), picker.GetCulture());

        public DateTime? ConvertBack(string? value)
        {
            if (!ClayDateText.TryParse(value, picker.TimeProvider.GetLocalNow().Date, out var date))
                throw new FormatException("Некорректная дата. Введите день, месяц и год, например 09.11.2026.");
            if (date is { } day && !picker.CanChoose(day))
                throw new FormatException("Дата вне допустимого диапазона или недоступна для выбора.");
            return date;
        }
    }
}
